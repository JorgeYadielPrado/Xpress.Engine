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
        var result = target.Delete(["Lote"], cancellationToken: cancel.Token);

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

            var result = target.Delete(["Show"], cancellationToken: Ct);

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
