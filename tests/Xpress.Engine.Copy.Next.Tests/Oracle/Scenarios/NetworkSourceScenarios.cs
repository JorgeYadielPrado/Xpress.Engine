namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F4c — Origen de red caído (plan §5, F4 flujo 5): se cae el recurso de red de origen y sus ficheros
/// esperan («esperando el origen») sin gastar intentos; cuando vuelve, se copian. Del motor viejo:
/// <c>NetworkTests</c>.
/// </summary>
public sealed class NetworkSourceScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IOException NetworkError() => new("La red se cortó (simulado).",
        OperatingSystem.IsWindows() ? unchecked((int)0x80070040) : OperatingSystem.IsMacOS() ? 50 : 100);

    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_network_source_that_drops_waits_without_spending_attempts_and_copies_when_it_returns(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 3; i++) src.File($"Share/e{i}.bin", 150_000, seed: i);
        var share = Path.Combine(src.Path, "Share");
        var away = Path.Combine(src.Path, "Share-caida");

        // Mientras el recurso está caído, toda lectura da error de red (como un SMB de verdad).
        var reads = 0;
        var down = 0;
        var back = Task.CompletedTask;
        var tap = new IoTap
        {
            BeforeRead = () =>
            {
                if (Volatile.Read(ref down) == 1) throw NetworkError();
                if (Interlocked.Increment(ref reads) != 2) return Task.CompletedTask;
                Volatile.Write(ref down, 1);
                Directory.Move(share, away);   // se cae: no está ni su raíz
                back = Task.Run(async () =>
                {
                    await Task.Delay(800, Ct);
                    Directory.Move(away, share);
                    Volatile.Write(ref down, 0);
                }, Ct);
                throw NetworkError();
            },
        };
        // La carpeta es su propio volumen, como \\servidor\recurso.
        await using var engine = engines.Create(new EngineSetup
        {
            Tap = tap,
            SharedChunk = 64 * 1024,
            VolumeOf = path => path.StartsWith(share, StringComparison.Ordinal) ? share : Path.GetPathRoot(path)!,
            SourceProbeEvery = TimeSpan.FromMilliseconds(100),
        });
        var job = engine.Copy([share], [await engine.AddTargetAsync(dst.Path)], new CopySetup { Retries = 0 });

        var outcome = await job.Completion.WaitAsync(Timeout, Ct);
        await back;
        var events = await job.EventsAsync();
        Assert.True(outcome == new Outcome(3, 0, 0, 0),
            $"{outcome}: {string.Join(" | ", events.Where(e => e.Kind == "FileFailed").Select(e => $"{e.Code} {e.Text}"))}");
        Assert.DoesNotContain(events, e => e.Kind == "FileRetrying");
        Assert.Contains(events, e => e is { Kind: "FileRequeued", Code: "SourceUnavailable" });
        Assertions.SameTree(share, dst.Path);
        Assertions.NoPartials(dst.Path);
    }

    // No vuelve: en el viejo, pasado el límite, la espera cuenta como intento; sin intentos, falla con su razón. El nuevo espera
    // sin límite (LostSourceScenarios).
    [Fact]
    public async Task A_network_source_that_does_not_return_fails_after_the_wait_limit()
    {
        var engines = Engines.Factories.Single(f => f.Name == "old");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 3; i++) src.File($"Share/e{i}.bin", 150_000, seed: i);
        var share = Path.Combine(src.Path, "Share");
        var away = Path.Combine(src.Path, "Share-caida");

        var down = 0;
        var tap = new IoTap
        {
            BeforeRead = () =>
            {
                if (Interlocked.Exchange(ref down, 1) == 0) Directory.Move(share, away);
                throw NetworkError();
            },
        };
        await using var engine = engines.Create(new EngineSetup
        {
            Tap = tap,
            SharedChunk = 64 * 1024,
            VolumeOf = path => path.StartsWith(share, StringComparison.Ordinal) ? share : Path.GetPathRoot(path)!,
            SourceProbeEvery = TimeSpan.FromMilliseconds(100),
            SourceWaitLimit = TimeSpan.FromMilliseconds(500),
        });
        var job = engine.Copy([share], [await engine.AddTargetAsync(dst.Path)], new CopySetup { Retries = 0 });

        Assert.Equal(new Outcome(0, 0, 3, 0), await job.Completion.WaitAsync(Timeout, Ct));
        var events = await job.EventsAsync();
        Assert.Contains(events, e => e is { Kind: "FileRequeued", Code: "SourceUnavailable" });
        Assertions.NoPartials(dst.Path);
    }

    // Cancelar mientras espera al origen termina al momento.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Cancelling_while_waiting_for_the_source_ends_at_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 3; i++) src.File($"Share/e{i}.bin", 150_000, seed: i);
        var share = Path.Combine(src.Path, "Share");
        var away = Path.Combine(src.Path, "Share-caida");

        var down = 0;
        var tap = new IoTap
        {
            BeforeRead = () =>
            {
                if (Interlocked.Exchange(ref down, 1) == 0) Directory.Move(share, away);
                throw NetworkError();
            },
        };
        await using var engine = engines.Create(new EngineSetup
        {
            Tap = tap,
            SharedChunk = 64 * 1024,
            VolumeOf = path => path.StartsWith(share, StringComparison.Ordinal) ? share : Path.GetPathRoot(path)!,
            SourceProbeEvery = TimeSpan.FromMilliseconds(100),
        });
        var job = engine.Copy([share], [await engine.AddTargetAsync(dst.Path)], new CopySetup { Retries = 0 });
        var limit = DateTime.UtcNow + Timeout;
        while (!engine.Seen.Any(e => e is { Kind: "FileRequeued", Code: "SourceUnavailable" }))
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó a esperar al origen");
            await Task.Delay(10, Ct);
        }

        job.Cancel();
        var outcome = await job.Completion.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(0, outcome.Completed);
        Assert.Equal(0, outcome.Failed);
        Assertions.NoPartials(dst.Path);
    }
}
