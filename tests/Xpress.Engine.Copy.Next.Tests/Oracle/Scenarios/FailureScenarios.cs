namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F4 — Cuando algo falla (plan §5): un error pasajero se reintenta tras su espera; uno definitivo falla
/// ya, sin reintentos, y el resto sigue; cancelar mientras se espera termina al momento. Del motor viejo:
/// <c>HardeningTests</c> (reintentos y errores definitivos).
/// </summary>
public sealed class FailureScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly int DiskFull = OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28;   // ERROR_DISK_FULL / ENOSPC
    private static readonly int Eio = OperatingSystem.IsWindows() ? unchecked((int)0x8007001F) : 5;          // ERROR_GEN_FAILURE / EIO

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(10, Ct);
        }
    }

    // Flujo 1: error pasajero. Se ve «reintentando» y luego se copia.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_passing_error_is_retried_and_the_file_is_copied(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 100_000, seed: 1);
        var failures = 2;
        var tap = new IoTap { BeforeWrite = () => Interlocked.Decrement(ref failures) >= 0 ? throw new IOException("Fallo de E/S.", Eio) : Task.CompletedTask };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var job = engine.Copy([file], [await engine.AddTargetAsync(dst.Path)], new CopySetup { RetryDelays = [TimeSpan.Zero] });

        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(2, (await job.EventsAsync()).Count(e => e.Kind == "FileRetrying"));
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
        Assertions.NoPartials(dst.Path);
    }

    // Sin intentos: falla con la razón del último error.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Without_attempts_left_the_file_fails(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 100_000, seed: 1);
        var tap = new IoTap { BeforeWrite = () => throw new IOException("Fallo de E/S.", Eio) };
        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var job = engine.Copy([file], [await engine.AddTargetAsync(dst.Path)], new CopySetup { Retries = 1, RetryDelays = [TimeSpan.Zero] });

        Assert.Equal(new Outcome(0, 0, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
        var events = await job.EventsAsync();
        // El nuevo tiene una vuelta más, al final (LostSourceScenarios).
        Assert.Equal(engines.Name == "new" ? 2 : 1, events.Count(e => e.Kind == "FileRetrying"));
        Assert.Single(events, e => e.Kind == "FileFailed");
        Assertions.NoPartials(dst.Path);
    }

    // Flujo 2: error definitivo. Falla ya, sin reintentos; los demás siguen.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_permanent_error_fails_at_once_and_the_rest_goes_on(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/big.bin", 300_000, seed: 1);
        src.File("Show/small.bin", 100_000, seed: 2);
        var writes = 0;   // solo falla la primera escritura
        var full = new IoTap
        {
            BeforeWrite = () => Interlocked.Increment(ref writes) == 1 ? throw new IOException("Disco lleno.", DiskFull) : Task.CompletedTask,
        };
        await using var engine = engines.Create(new EngineSetup { Tap = full });
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path)],
            new CopySetup { RetryDelays = [TimeSpan.FromMinutes(5)] });

        // Con 5 minutos de espera, un reintento no acabaría a tiempo: falla sin reintentar.
        Assert.Equal(new Outcome(1, 0, 1, 0), await job.Completion.WaitAsync(Timeout, Ct));
        var events = await job.EventsAsync();
        Assert.DoesNotContain(events, e => e.Kind == "FileRetrying");
        Assert.Equal("DiskFull", Assert.Single(events, e => e.Kind == "FileFailed").Code);
        Assertions.NoPartials(dst.Path);
    }

    // HardeningTests.Cancel_while_waiting_for_a_retry_closes_the_job_at_once
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Cancelling_while_waiting_for_a_retry_closes_the_job_at_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 10_000);
        Directory.CreateDirectory(Path.Combine(dst.Path, "a.bin"));   // una carpeta con ese nombre impide terminar
        await using var engine = engines.Create();
        var job = engine.Copy([file], [await engine.AddTargetAsync(dst.Path)], new CopySetup { RetryDelays = [TimeSpan.FromMinutes(5)] });

        await WaitUntilAsync(() => engine.Seen.Any(e => e.Kind == "FileRetrying"), "reintentando");
        job.Cancel();

        Assert.Equal(new Outcome(0, 0, 0, 1), await job.Completion.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assertions.NoPartials(dst.Path);
    }

    // HardeningTests.Source_changed_during_copy_is_detected_and_copied_again
    [Theory, MemberData(nameof(Engines.WithIsolation), MemberType = typeof(Engines))]
    public async Task A_source_changed_mid_copy_is_copied_again_whole(EngineFactory engines, bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("growing.bin", 4_000_000, seed: 1);
        var changed = 0;
        var tap = new IoTap
        {
            BeforeRead = () =>
            {
                // Crece justo después de empezar a leerlo.
                if (Interlocked.Exchange(ref changed, 1) == 0)
                {
                    using var stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    stream.Write(new byte[50_000]);
                }
                return Task.CompletedTask;
            },
        };
        await using var engine = engines.Create(new EngineSetup { Tap = tap, SharedChunk = 64 * 1024, Memory = new MemorySetup { LimitRam = true, ExtraRam = 0 } });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });
        var job = engine.Copy([file], [target], new CopySetup { RetryDelays = [TimeSpan.Zero] });

        Assert.Equal(new Outcome(1, 0, 0, 0), await job.Completion.WaitAsync(Timeout, Ct));
        Assert.Contains(await job.EventsAsync(), e => e.Kind == "FileRetrying");
        Assertions.SameFile(file, Path.Combine(dst.Path, "growing.bin"));   // la versión nueva, entera
        Assertions.NoPartials(dst.Path);
    }
}
