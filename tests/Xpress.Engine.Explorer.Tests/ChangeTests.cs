using Xpress.Engine.Copy.Next;
using Xpress.Engine.Copy.Next.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Crear, cambiar de nombre y borrar. Lo que ya hacía el viejo, en los dos.</summary>
public sealed class ChangeTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static string Show(TempDir src)
    {
        for (var i = 1; i <= 3; i++) src.File($"Show/e{i}.bin", 50_000, seed: i);
        return In(src.Path, "Show");
    }

    [Theory, ClassData(typeof(Explorers))]
    public async Task A_new_folder_and_a_new_name(bool next)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var explorer = await Explorers.CreateAsync(next, dst.Path);
        await (await explorer.ThrowAsync(Show(src), 3)).WaitAsync(Timeout, Ct);

        Assert.Equal("Serie", await explorer.RenameAsync("Show", "Serie"));
        Assert.Equal([In("Serie", "e1.bin"), In("Serie", "e2.bin"), In("Serie", "e3.bin")], (await explorer.DeliveredAsync()).Order());
        Assert.All(await explorer.BrowseAsync("Serie"), r => Assert.Equal("Delivered", r.State));
        Assert.Equal(In("Serie", "Temporada 1"), await explorer.CreateFolderAsync("Serie", "  Temporada 1 "));
        Assert.True(Directory.Exists(In(dst.Path, "Serie", "Temporada 1")));

        await Assert.ThrowsAsync<IOException>(() => explorer.CreateFolderAsync("Serie", "Temporada 1"));
        await Assert.ThrowsAsync<IOException>(() => explorer.RenameAsync(In("Serie", "e1.bin"), "e2.bin"));
        await Assert.ThrowsAsync<FileNotFoundException>(() => explorer.RenameAsync("no está", "x"));
        foreach (var bad in new[] { "", "  ", "..", "a/b", "a\\b" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => explorer.CreateFolderAsync("", bad));
            await Assert.ThrowsAsync<ArgumentException>(() => explorer.RenameAsync("Serie", bad));
        }
        Assert.Equal(50_000, new FileInfo(In(dst.Path, "Serie", "e2.bin")).Length);
    }

    [Theory, ClassData(typeof(Explorers))]
    public async Task Only_the_case_of_a_name_can_change(bool next)
    {
        using var dst = new TempDir("dst");
        dst.File("show/a.bin", 10);
        await using var explorer = await Explorers.CreateAsync(next, dst.Path);
        await explorer.RenameAsync("show", "SHOW");
        await explorer.RenameAsync(In("SHOW", "a.bin"), "A.bin");
        Assert.Equal(["SHOW"], Directory.GetDirectories(dst.Path).Select(Path.GetFileName));
        Assert.Equal(["A.bin"], Directory.GetFiles(In(dst.Path, "SHOW")).Select(Path.GetFileName));
    }

    [Theory, ClassData(typeof(Explorers))]
    public async Task What_is_deleted_stops_counting_and_can_be_copied_again(bool next)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var explorer = await Explorers.CreateAsync(next, dst.Path);
        await (await explorer.ThrowAsync(Show(src), 3)).WaitAsync(Timeout, Ct);

        // Lo que ya no estaba no es un fallo, ni cuenta como borrado.
        var done = await explorer.DeleteAsync([In("Show", "e1.bin"), "no está"]);
        Assert.Equal((1, 50_000L, 0), (done.Files, done.Bytes, done.Failed.Count));
        Assert.Equal(2, (await explorer.DeliveredAsync()).Count);

        await (await explorer.ThrowAsync(Show(src), 1)).WaitAsync(Timeout, Ct);
        Assert.Equal(3, (await explorer.DeliveredAsync()).Count);
        Assert.Equal(3, (await explorer.DeleteAsync(["Show"])).Files);
        Assert.Empty(await explorer.DeliveredAsync());
        Assert.False(Directory.Exists(In(dst.Path, "Show")));
    }

    [Theory, ClassData(typeof(Explorers))]
    public async Task What_is_being_copied_is_not_touched(bool next)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var explorer = await Explorers.CreateAsync(next, dst.Path);
        explorer.Pause();
        var done = await explorer.ThrowAsync(Show(src), 3);
        dst.File("Show/viejo.bin", 10);

        await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.RenameAsync("Show", "Otra"));
        // El viejo lanza; el nuevo borra por detrás y lo dice en el resultado.
        if (next) Assert.Equal(["Show"], (await explorer.DeleteAsync(["Show"])).Failed);
        else await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.DeleteAsync(["Show"]));
        Assert.True(File.Exists(In(dst.Path, "Show", "viejo.bin")));
        Assert.Equal(1, (await explorer.DeleteAsync([In("Show", "viejo.bin")])).Files);   // lo de al lado, sí

        explorer.Resume();
        await done.WaitAsync(Timeout, Ct);
        Assert.Equal(3, (await explorer.DeliveredAsync()).Count);
    }

    [Theory, ClassData(typeof(Explorers))]
    public async Task The_folders_left_empty_go_too_up_to_the_open_one(bool next)
    {
        using var dst = new TempDir("dst");
        dst.File("a/b/c/solo.bin", 1_000);
        dst.File("a/b/c/.DS_Store", 10);   // lo del sistema no es contenido
        dst.File("x/y/uno.bin", 1_000);
        dst.File("x/otro.bin", 1_000);
        dst.File("m/n/o/p.bin", 1_000);
        await using var explorer = await Explorers.CreateAsync(next, dst.Path);

        Assert.Empty((await explorer.DeleteAsync([In("a", "b", "c", "solo.bin"), In("x", "y", "uno.bin")])).Failed);
        Assert.Empty((await explorer.DeleteAsync([In("m", "n", "o", "p.bin")], open: In("m", "n"))).Failed);
        Assert.Equal(["m", In("m", "n"), "x"], Directory.GetDirectories(dst.Path, "*", SearchOption.AllDirectories).Select(d => Path.GetRelativePath(dst.Path, d)).Order());
        Assert.True(File.Exists(In(dst.Path, "x", "otro.bin")));
    }

    [Theory, ClassData(typeof(Explorers))]
    public async Task What_will_not_go_does_not_hold_back_the_rest(bool next)
    {
        if (OperatingSystem.IsWindows()) Assert.Skip("Sin permisos POSIX para que no se deje");
        else
        {
            using var dst = new TempDir("dst");
            dst.File("Show/fijo/x.bin", 100);
            dst.File("Show/a/b/uno.bin", 100);
            dst.File("Show/dos.bin", 100);
            var locked = In(dst.Path, "Show", "fijo");
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try
            {
                await using var explorer = await Explorers.CreateAsync(next, dst.Path);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var done = await explorer.DeleteAsync(["Show"]);
                Assert.Equal(2, done.Files);
                Assert.Equal([In("Show", "fijo", "x.bin")], done.Failed);
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), "sin permiso, esperar no arregla nada");
                Assert.False(Directory.Exists(In(dst.Path, "Show", "a")));
                Assert.True(File.Exists(In(locked, "x.bin")));
            }
            finally
            {
                File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
    }
}
