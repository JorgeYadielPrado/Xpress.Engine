using System.Diagnostics;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Que el equipo no se duerma mientras quede algo por copiar.</summary>
public sealed class KeepAwakeTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Watched : IKeepAwake
    {
        private int _held, _starts;
        public bool IsHeld => Volatile.Read(ref _held) == 1;
        public int Starts => Volatile.Read(ref _starts);
        public IDisposable Start(string reason)
        {
            Assert.NotEmpty(reason);
            Interlocked.Increment(ref _starts);
            Assert.Equal(1, Interlocked.Increment(ref _held));
            return new Held(this);
        }
        private sealed class Held(Watched owner) : IDisposable { public void Dispose() => Assert.Equal(0, Interlocked.Decrement(ref owner._held)); }
    }

    private sealed class Away : IDeviceProbe
    {
        public volatile string? Root;
        public bool RootExists(string root) => root != Root && Disks.Presence.RootExists(root);
        public bool Responds(string root) => root != Root && Disks.Presence.Responds(root);
        public long? FreeSpace(string root) => Disks.Presence.FreeSpace(root);
    }

    [Fact]
    public async Task Awake_while_there_is_something_to_do_and_no_longer()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var awake = new Watched();
        await using var engine = CopyEngine.Create(null, new EngineServices { Awake = awake });
        var target = await engine.AddTargetAsync(dst.Path);
        await Task.Delay(100, Ct);
        Assert.Equal(0, awake.Starts);                      // con un disco puesto y nada que copiar, puede dormirse
        for (var i = 0; i < 20; i++)
        {
            src.File($"Show/{i}.bin", 100_000 + i, seed: i);
        }

        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);
        await UntilAsync(() => !awake.IsHeld);
        Assert.Equal(1, awake.Starts);                      // una vez, no una por fichero
    }

    // En pausa queda trabajo: tampoco se duerme.
    [Fact]
    public async Task Paused_it_stays_awake()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var awake = new Watched();
        await using var engine = CopyEngine.Create(null, new EngineServices { Awake = awake });
        var target = await engine.AddTargetAsync(dst.Path);
        target.Pause();
        var job = engine.Copy([src.File("a.bin", 2_000_000)], [target]);
        while (await target.WorkCountAsync() == 0)
        {
            await Task.Delay(5, Ct);
        }

        await Task.Delay(300, Ct);
        Assert.True(awake.IsHeld);
        target.Resume();
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        await UntilAsync(() => !awake.IsHeld);
        Assert.Equal(1, awake.Starts);
    }

    // Se fue un disco, el de origen o uno de destino: sigue despierto, o no notaría que vuelve.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Waiting_for_a_disk_it_stays_awake(bool source)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var (awake, away) = (new Watched(), new Away());
        await using var engine = CopyEngine.Create(new EngineOptions { Timings = new EngineTimings { SourceProbeEvery = TimeSpan.FromMilliseconds(100), DeviceProbeWindow = TimeSpan.FromMilliseconds(20) } },
            new EngineServices { Awake = awake, Devices = away, Volumes = new OneVolume(src.Path), Throttle = new FailsWhile(() => away.Root is not null) });
        var target = await engine.AddTargetAsync(dst.Path);
        away.Root = source ? src.Path : dst.Path;
        var job = engine.Copy([src.File("a.bin", 2_000_000)], [target]);
        await Task.Delay(1_500, Ct);
        Assert.True(awake.IsHeld);
        away.Root = null;
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        await UntilAsync(() => !awake.IsHeld);
    }

    private sealed class OneVolume(string root) : IVolumes { public string RootOf(string fullPath) => root; }

    private sealed class FailsWhile(Func<bool> away) : IIoThrottle
    {
        public Task BeforeReadAsync(string path, int size) => away() ? throw new IOException("no está") : Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Task.CompletedTask;
    }

    [Fact]
    public async Task Closing_lets_it_sleep_and_it_can_be_turned_off()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 2_000_000);
        var awake = new Watched();
        var never = new FailsWhile(() => true);
        await using (var engine = CopyEngine.Create(null, new EngineServices { Awake = awake, Throttle = never }))
        {
            _ = engine.Copy([file], [await engine.AddTargetAsync(dst.Path)]);
            await UntilAsync(() => awake.IsHeld);
        }
        Assert.False(awake.IsHeld);

        var off = new Watched();
        await using var quiet = CopyEngine.Create(new EngineOptions { KeepAwake = false }, new EngineServices { Awake = off });
        await quiet.Copy([file], [await quiet.AddTargetAsync(dst.Path)]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(0, off.Starts);
    }

    // Que el sistema se entere de verdad: se le pregunta a él.
    [Fact]
    public void The_mac_says_who_keeps_it_awake()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "pmset, solo en macOS");
        var name = "Xpress prueba " + Guid.NewGuid().ToString("N");
        using (Platform.Current.Start(name))
        {
            Assert.Contains(name, Assertions_());
        }

        Assert.DoesNotContain(name, Assertions_());

        static string Assertions_()
        {
            using var process = Process.Start(new ProcessStartInfo("pmset", ["-g", "assertions"]) { RedirectStandardOutput = true })!;
            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return text;
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó");
            await Task.Delay(5, Ct);
        }
    }
}
