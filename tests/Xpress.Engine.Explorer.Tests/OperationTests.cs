using Xpress.Engine.Copy;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Borrar por detrás: turnos, cancelar, discos que no se dejan, papelera. Solo el nuevo.</summary>
public sealed class OperationTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; !done(); i++)
        {
            Assert.True(i < 1_000, "no llega");
            await Task.Delay(10, Ct);
        }
    }

    [Fact]
    public async Task Several_deletes_on_a_disk_wait_their_turn_and_can_be_cancelled()
    {
        using var disk = new TempDir("disk");
        for (var i = 0; i < 20; i++)
        {
            disk.File($"Lote/f{i:00}.bin", 1_000);
        }

        disk.File("Otra/x.bin", 10);
        disk.File("Tres/x.bin", 10);
        using var go = new SemaphoreSlim(5);
        var editor = new TestEditor { OnDelete = _ => go.Wait(Ct) };
        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine, editor);

        var first = explorer.Delete([In(disk.Path, "Lote")]);
        await UntilAsync(() => editor.Tries.Count == 6);
        var second = explorer.Delete([In(disk.Path, "Otra")]);
        var third = explorer.Delete([In(disk.Path, "Tres")]);
        Assert.Equal((OperationState.Running, OperationState.Waiting), (first.State, second.State));
        Assert.Equal([first, second, third], explorer.Operations);
        Assert.Equal(new OperationProgress(5, 20, 5_000, 20_000), await first.ProgressAsync());
        // Mientras, se sigue mirando y cambiando nombres.
        await explorer.CreateFolderAsync(disk.Path, "Nueva").WaitAsync(_timeout, Ct);
        Assert.Equal(["Lote", "Nueva", "Otra", "Tres"], (await explorer.ListAsync(disk.Path)).Entries.Select(e => e.Name));

        third.Cancel();
        var none = await third.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((0, true), (none.Files, none.Cancelled));
        first.Cancel();
        go.Release(100);
        var cut = await first.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((true, 6, 0), (cut.Cancelled, cut.Files, cut.Failed.Count));   // el que tenía entre manos se acaba
        Assert.Equal(14, Directory.GetFiles(In(disk.Path, "Lote")).Length);
        var whole = await second.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((1, false), (whole.Files, whole.Cancelled));
        Assert.Empty(explorer.Operations);
        Assert.True(Directory.Exists(In(disk.Path, "Tres")));
    }

    [Fact]
    public async Task What_another_program_holds_is_tried_again_until_it_lets_go()
    {
        using var disk = new TempDir("disk");
        var held = disk.File("Show/a/retenido.bin", 100);
        disk.File("Show/b/libre.bin", 100);
        var editor = new TestEditor();
        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine, editor);
        editor.OnDelete = p => { if (p == held && editor.TriesOf(held) <= 3) { throw new IOException("ocupado"); } };
        var done = await explorer.Delete([In(disk.Path, "Show")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((2, 0), (done.Files, done.Failed.Count));
        Assert.False(Directory.Exists(In(disk.Path, "Show")));

        // Si no lo suelta, se dice de él y no de las carpetas que lo tienen.
        disk.File("Show/a/retenido.bin", 100);
        editor.HeldFor = TimeSpan.FromMilliseconds(300);
        editor.OnDelete = p => { if (p == held) { throw new IOException("ocupado"); } };
        done = await explorer.Delete([In(disk.Path, "Show")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal([new ChangeFailure(held, "ocupado")], done.Failed);

        // Y mientras se insiste, se puede dejar.
        editor.HeldFor = TimeSpan.FromMinutes(5);
        var tries = editor.TriesOf(held);
        var waiting = explorer.Delete([In(disk.Path, "Show")]);
        await UntilAsync(() => editor.TriesOf(held) > tries + 1);
        waiting.Cancel();
        Assert.True((await waiting.Completion.WaitAsync(_timeout, Ct)).Cancelled);
    }

    [Fact]
    public async Task A_hung_disk_ends_its_part_and_does_not_hold_the_other()
    {
        using var disk = new TempDir("disk");
        var (a, b) = (disk.File("A/x.bin", 10), disk.File("B/y.bin", 10));
        using var never = new ManualResetEventSlim();
        var editor = new TestEditor { HeldFor = TimeSpan.Zero, OnDelete = p => { if (p == a) { never.Wait(Ct); } } };
        await using var engine = CopyEngine.Create();
        // Dos carpetas que hacen de dos discos.
        await using var explorer = TestDisk.Explorer(engine, editor, p => In(disk.Path, FilePath.FirstBelow(disk.Path, p)), answer: TimeSpan.FromMilliseconds(500));
        var done = await explorer.Delete([a, b]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((1, a), (done.Files, Assert.Single(done.Failed).Path));
        Assert.False(File.Exists(b));
        never.Set();
    }

    [Fact]
    public async Task A_whole_disk_another_disk_inside_or_nothing_is_refused()
    {
        using var home = new TempDir("disk");
        // Una carpeta que hace de disco, con otro montado dentro.
        var disk = In(home.Path, "D");
        var mounted = In(disk, "Montajes", "USB");
        var inOther = home.File("D/Montajes/USB/x.bin", 10);
        var editor = new TestEditor();
        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine, editor, p => FilePath.IsIn(mounted, p) ? mounted : disk);
        foreach (var whole in new[] { disk, mounted })
        {
            Assert.Throws<ArgumentException>(() => explorer.Delete([whole]));
            await Assert.ThrowsAsync<ArgumentException>(() => explorer.RenameAsync(whole, "x"));
        }
        var done = await explorer.Delete([In(disk, "Montajes")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(In(disk, "Montajes"), Assert.Single(done.Failed).Path);
        Assert.Throws<ArgumentException>(() => explorer.Delete([]));
        Assert.Throws<ArgumentException>(() => explorer.Delete(["Fotos"]));
        Assert.Throws<ArgumentException>(() => explorer.Delete([inOther], new DeleteOptions { ToTrash = true }));   // no hay papelera
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => explorer.CreateFolderAsync(In(disk, "no está"), "x"));
        Assert.True(File.Exists(inOther));
        Assert.Empty(editor.Tries);
    }

    [Fact]
    public async Task The_folder_of_a_target_is_not_taken_from_it()
    {
        using var disk = new TempDir("disk");
        var target = Directory.CreateDirectory(In(disk.Path, "Discos", "A")).FullName;
        await using var engine = CopyEngine.Create();
        await engine.AddTargetAsync(target);
        await using var explorer = TestDisk.Explorer(engine);
        foreach (var path in new[] { target, In(disk.Path, "Discos") })
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => explorer.RenameAsync(path, "x"));
            Assert.Equal(path, Assert.Single((await explorer.Delete([path]).Completion).Failed).Path);
        }
        // Tampoco al quitar las que quedan vacías.
        await explorer.Delete([disk.File("Discos/A/x.bin", 10)], new DeleteOptions { CleanUpTo = disk.Path }).Completion;
        Assert.Equal(["A"], (await explorer.ListAsync(In(disk.Path, "Discos"))).Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task A_link_goes_without_touching_where_it_leads()
    {
        using var disk = new TempDir("disk");
        disk.File("Lejos/x.bin", 10);
        Directory.CreateDirectory(In(disk.Path, "Show"));
        try
        {
            Directory.CreateSymbolicLink(In(disk.Path, "Show", "carpeta"), In(disk.Path, "Lejos"));
            File.CreateSymbolicLink(In(disk.Path, "Show", "roto"), In(disk.Path, "no está"));
        }
        catch (IOException) when (OperatingSystem.IsWindows()) { Assert.Skip("Windows no deja crear enlaces sin permiso"); }
        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Equal(In(disk.Path, "Show", "salto"), await explorer.RenameAsync(In(disk.Path, "Show", "carpeta"), "salto"));
        var done = await explorer.Delete([In(disk.Path, "Show")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((2, 0), (done.Files, done.Failed.Count));
        Assert.False(Directory.Exists(In(disk.Path, "Show")));
        Assert.True(File.Exists(In(disk.Path, "Lejos", "x.bin")));
    }

    private sealed class Bin(string folder) : IRecycleBin
    {
        public void Recycle(string path)
        {
            TestDisk.MustBeTemporary(path);
            if (path.EndsWith("sin papelera", StringComparison.Ordinal))
            {
                throw new NotSupportedException("no hay");
            }

            if (Directory.Exists(path))
            {
                Directory.Move(path, In(folder, Path.GetFileName(path)));
            }
            else
            {
                File.Move(path, In(folder, Path.GetFileName(path)));
            }
        }
    }

    [Fact]
    public async Task To_the_trash_each_thing_goes_whole_and_nothing_is_deleted_instead()
    {
        using var disk = new TempDir("disk");
        using var bin = new TempDir("bin");
        disk.File("Show/a/x.bin", 100);
        disk.File("suelto.bin", 50);
        disk.File("sin papelera", 5);
        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine, bin: new Bin(bin.Path));
        // La carpeta y algo suyo a la vez: va una vez.
        var operation = explorer.Delete([In(disk.Path, "Show"), In(disk.Path, "Show", "a", "x.bin"), In(disk.Path, "suelto.bin"), In(disk.Path, "sin papelera")], new DeleteOptions { ToTrash = true });
        var done = await operation.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((OperationKind.Recycle, 2, new ChangeFailure(In(disk.Path, "sin papelera"), "no hay")), (operation.Kind, done.Files, Assert.Single(done.Failed)));
        Assert.True(File.Exists(In(bin.Path, "Show", "a", "x.bin")));
        Assert.Equal(["sin papelera"], (await explorer.ListAsync(disk.Path)).Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task On_exfat_accented_names_are_renamed_and_deleted_as_listed()
    {
        await using var disk = await ExFatDisk.CreateAsync();
        foreach (var name in new[] { "Música/Canción.txt", "Música/\uFEFFmañana.txt", "Año/uno.txt" })
        {
            disk.File(name);
        }

        await using var engine = CopyEngine.Create();
        await using var explorer = TestDisk.Explorer(engine);
        async Task<string> Listed(string name) => (await explorer.ListAsync(disk.Root)).Entries.Single(e => e.Name.Normalize() == name).Path;

        await explorer.RenameAsync(await Listed("Año"), "Niño");
        var inside = (await explorer.ListAsync(await Listed("Música"))).Entries;
        await explorer.RenameAsync(inside.Single(e => e.Name.StartsWith('C')).Path, "Otra canción.txt");
        Assert.Equal(["mañana.txt", "Otra canción.txt"], (await explorer.ListAsync(await Listed("Música"))).Entries.Select(e => e.Name.Normalize()));

        var done = await explorer.Delete([await Listed("Música"), await Listed("Niño")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Empty(done.Failed);
        Assert.True(done.Files is 3 or 6, $"{done.Files}");   // macOS le pone a veces a cada uno su «._», y también se cuenta
        Assert.Empty(disk.Listed(""));
    }

    // Se borra mientras se copia: la escritura espera, y todo llega.
    [Fact]
    public async Task Deleting_while_copying_cuts_nothing()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 6; i++)
        {
            src.File($"Show/g{i}.bin", 8_000_000, seed: i);
        }

        for (var i = 0; i < 200; i++)
        {
            dst.File($"Viejo/{i}.bin", 100);
        }

        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(dst.Path);
        await using var explorer = TestDisk.Explorer(engine);
        var job = engine.Copy([In(src.Path, "Show")], [target]);
        var done = await explorer.Delete([In(dst.Path, "Viejo")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((200, 0), (done.Files, done.Failed.Count));
        var copied = await job.Completion.WaitAsync(_timeout, Ct);
        Assert.Equal((6, 0), (copied.Completed, copied.Failed));
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(File.ReadAllBytes(In(src.Path, "Show", $"g{i}.bin")), File.ReadAllBytes(In(dst.Path, "Show", $"g{i}.bin")));
        }
    }
}
