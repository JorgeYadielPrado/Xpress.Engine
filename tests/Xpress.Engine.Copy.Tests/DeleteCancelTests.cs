namespace Xpress.Engine.Copy.Tests;

/// <summary>Borrar se puede cancelar, y lo que no se deja borrar no retiene a lo demás.</summary>
public sealed class DeleteCancelTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cancelling_a_delete_stops_it_and_what_was_deleted_stops_counting()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 20; i++) src.File($"Lote/f{i:00}.bin", 10_000, seed: i);
        var io = new FakeEngineIo();
        await using var engine = CopyEngine.Create(null, new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path);
        await engine.Copy([Path.Combine(src.Path, "Lote")], [target]).Completion.WaitAsync(Timeout, Ct);

        using var cancel = new CancellationTokenSource();
        var seen = 0;
        io.OnDelete = _ => { if (++seen == 5) cancel.Cancel(); };
        var result = target.Explorer.Delete(["Lote"], cancellationToken: cancel.Token);

        Assert.True(result.Cancelled);
        Assert.Equal(5, result.Files);
        Assert.Empty(result.Failed);
        Assert.Equal(15, Directory.GetFiles(Path.Combine(dst.Path, "Lote")).Length);
        var stats = engine.GetSnapshot().Targets.Single();
        Assert.Equal((15, 15), (stats.FilesDone, stats.FilesTotal));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task A_file_that_will_not_go_leaves_the_empty_folders_around_it_deleted()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS() || OperatingSystem.IsLinux(), "Sin permisos POSIX para bloquear un borrado");
        using var dst = new TempDir("dst");
        dst.File("Show/fijo/x.bin", 100, seed: 1);
        dst.File("Show/a/b/uno.bin", 100, seed: 2);
        dst.File("Show/dos.bin", 100, seed: 3);
        var locked = Path.Combine(dst.Path, "Show", "fijo");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);   // no deja borrar lo de dentro
        try
        {
            await using var engine = CopyEngine.Create();
            var target = engine.AddTarget(dst.Path);

            var result = target.Explorer.Delete(["Show"], cancellationToken: Ct);

            Assert.Equal(2, result.Files);
            Assert.Contains(result.Failed, f => f.Path == Path.Combine("Show", "fijo", "x.bin"));
            Assert.False(Directory.Exists(Path.Combine(dst.Path, "Show", "a")));
            Assert.True(File.Exists(Path.Combine(locked, "x.bin")));
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}

public sealed class DeleteRetryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_file_the_system_holds_for_a_while_is_retried_until_it_goes()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/a/retenido.bin", 100, seed: 1);
        dst.File("Show/b/libre.bin", 100, seed: 2);
        var io = new FakeEngineIo();
        await using var engine = CopyEngine.Create(null, new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path);
        // Como Spotlight tras copiar: los primeros intentos, «ocupado».
        var attempts = 0;
        io.OnDelete = f => { if (f.EndsWith("retenido.bin", StringComparison.Ordinal) && ++attempts <= 4) throw new IOException("ocupado"); };

        var result = target.Explorer.Delete(["Show"], cancellationToken: Ct);

        Assert.Empty(result.Failed);
        Assert.Equal(2, result.Files);
        Assert.Equal(5, attempts);
        Assert.False(Directory.Exists(Path.Combine(dst.Path, "Show")));
    }

    [Fact]
    public async Task Waiting_for_a_held_file_can_be_cancelled_and_never_outlasts_the_stall_timeout()
    {
        using var dst = new TempDir("dst");
        dst.File("Show/retenido.bin", 100, seed: 1);
        var io = new FakeEngineIo { OnDelete = _ => throw new IOException("ocupado") };
        await using var engine = CopyEngine.Create(new EngineOptions { StallTimeout = TimeSpan.FromSeconds(30) }, new EngineServices { Io = io });
        var target = engine.AddTarget(dst.Path);

        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await Task.Run(() => target.Explorer.Delete(["Show"], cancellationToken: cancel.Token), Ct);

        Assert.True(result.Cancelled);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"tardó {watch.Elapsed}");
        Assert.True(File.Exists(Path.Combine(dst.Path, "Show", "retenido.bin")));
    }
}

/// <summary>Mientras se borra, el lector de fondo del explorador no abre carpetas del destino.</summary>
public sealed class IndexHoldTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_background_reader_waits_while_held_and_goes_on_after()
    {
        using var dst = new TempDir("dst");
        for (var i = 0; i < 5; i++) dst.File($"d{i}/f.bin", 10, seed: i);
        var index = new Internal.DeviceIndex(SystemClock.Instance, dst.Path, IndexDepth.Full, 1000,
            connected: () => true, busy: () => false, ownLive: _ => false,
            new Internal.Texts(System.Globalization.CultureInfo.InvariantCulture), Ct);

        using (index.HoldReading())
        {
            index.Get("", out _);   // una visita lee al momento; lo de dentro queda para el lector de fondo
            var visited = index.DiskReads;
            await Task.Delay(300, Ct);
            Assert.Equal(visited, index.DiskReads);
        }
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (index.DiskReads < 6 && DateTime.UtcNow < deadline) await Task.Delay(20, Ct);
        Assert.True(index.DiskReads >= 6, $"lecturas: {index.DiskReads}");
    }
}
