using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Pasar cosas de un panel a otro: copiar, mover, duplicar y qué se hace con lo que ya hay. Cada carpeta temporal hace de disco.</summary>
public sealed class PasteTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static readonly PasteOptions _move = new() { Move = true };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);
    private static string Text(string path) => File.ReadAllText(path);

    private static string Write(TempDir disk, string relative, string text)
    {
        var path = In(disk.Path, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static async Task<OperationResult> DoneAsync(Operation operation) => await operation.Completion.WaitAsync(_timeout, Ct);

    /// <summary>Todo lo que hay en una carpeta, también las vacías (con «/» al final).</summary>
    private static List<string> Tree(string folder) =>
        [.. Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Where(p => !Directory.Exists(p) || !Directory.EnumerateFileSystemEntries(p).Any())
            .Select(p => (Path.GetRelativePath(folder, p) + (Directory.Exists(p) ? "/" : "")).Replace('\\', '/').Normalize()).Order(StringComparer.Ordinal)];

    // Un explorador copia todo: lo oculto, lo vacío y las carpetas sin nada.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_folder_arrives_whole_to_another_disk(bool move)
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        a.File("Fotos/2024/playa.jpg", 3_000_000, seed: 1);
        a.File("Fotos/.oculto", 10, seed: 2);
        a.File("Fotos/vacío.txt", 0);
        Directory.CreateDirectory(In(a.Path, "Fotos", "Nada", "Dentro"));
        var suelto = a.File("suelto.bin", 20, seed: 3);
        Directory.CreateDirectory(In(b.Path, "Copia"));
        var before = Tree(In(a.Path, "Fotos"));
        await using var engine = TestDisk.Engine(a, b);
        await using var explorer = TestDisk.Explorer(engine);

        var operation = explorer.Paste([In(a.Path, "Fotos"), suelto], In(b.Path, "Copia"), new PasteOptions { Move = move });
        var done = await DoneAsync(operation);
        Assert.Equal((move ? OperationKind.Move : OperationKind.Copy, 4, 3_000_030L), (operation.Kind, done.Files, done.Bytes));
        Assert.Empty(done.Failed);
        Assert.Equal(before, Tree(In(b.Path, "Copia", "Fotos")));
        Assert.Equal(new OperationProgress(4, 4, 3_000_030, 3_000_030), await operation.ProgressAsync());
        if (move)
        {
            Assert.Empty(Directory.EnumerateFileSystemEntries(a.Path));
        }
        else
        {
            Assert.Equal(before, Tree(In(a.Path, "Fotos")));
        }

        Assert.Equal(["Copia"], Directory.EnumerateFileSystemEntries(b.Path).Select(Path.GetFileName));   // ni una marca en su raíz
    }

    [Fact]
    public async Task To_several_disks_at_once_and_a_paused_one_does_not_hold_the_other()
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        a.File("Show/x.bin", 2_000_000, seed: 1);
        c.File("Show/otro.bin", 10);
        await using var engine = TestDisk.Engine(a, b, c);
        var slow = await engine.AddTargetAsync(b.Path);
        slow.Pause();
        await using var explorer = TestDisk.Explorer(engine);
        var operation = explorer.Paste([In(a.Path, "Show")], [b.Path, c.Path]);
        // El fichero ya tiene su nombre un momento antes de que se cuente.
        while (!File.Exists(In(c.Path, "Show (2)", "x.bin")) || (await operation.ProgressAsync()).Files == 0)
        {
            await Task.Delay(10, Ct);
        }

        Assert.False(operation.Completion.IsCompleted);
        Assert.Equal(1, (await operation.ProgressAsync()).Files);
        Assert.Equal(1, (await explorer.ListAsync(b.Path)).Entries.Single().Pending);   // lo que va a llegar se ve
        slow.Resume();
        Assert.Equal(2, (await DoneAsync(operation)).Files);
        Assert.Equal(["Show/x.bin"], Assertions.Files(b.Path));
    }

    [Fact]
    public async Task In_its_own_folder_it_is_duplicated_with_a_free_name()
    {
        using var a = new TempDir("a");
        var file = Write(a, "nota (2019).txt", "hola");
        Write(a, ".oculto", "x");
        Write(a, "Show/x.txt", "x");
        await using var engine = TestDisk.Engine(a);
        await using var explorer = TestDisk.Explorer(engine);
        string[] all = [file, In(a.Path, ".oculto"), In(a.Path, "Show")];
        foreach (var _ in new[] { 1, 2 })
        {
            Assert.Empty((await DoneAsync(explorer.Paste(all, a.Path, new PasteOptions { Existing = Existing.Replace }))).Failed);
        }

        Assert.Equal([".oculto", ".oculto (2)", ".oculto (3)", "Show (2)/x.txt", "Show (3)/x.txt", "Show/x.txt", "nota (2019) (2).txt", "nota (2019) (3).txt", "nota (2019).txt"], Tree(a.Path));
        // Moverlo a donde ya está no es nada.
        Assert.Equal((0, 0), await DoneAsync(explorer.Paste(all, a.Path, _move)) is var r ? (r.Files, r.Failed.Count) : default);
        Assert.Equal("hola", Text(file));
    }

    /// <summary>Lo mismo al copiar a otro disco y al mover dentro del suyo.</summary>
    [Theory]
    [InlineData(false, "KeepBoth")]
    [InlineData(false, "Skip")]
    [InlineData(false, "Replace")]
    [InlineData(true, "KeepBoth")]
    [InlineData(true, "Skip")]
    [InlineData(true, "Replace")]
    public async Task What_was_there_is_kept_or_replaced_as_asked(bool here, string existing)
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        Write(a, "De/Show/x.txt", "nuevo x");
        Write(a, "De/Show/Sub/y.txt", "nuevo y");
        Write(a, "De/Show/solo.txt", "nuevo solo");
        Write(a, "De/suelto.txt", "nuevo suelto");
        Write(a, "De/tipo", "un fichero");
        var disk = here ? a : b;
        Write(disk, "A/Show/x.txt", "viejo x");
        Write(disk, "A/Show/Sub/y.txt", "viejo y");
        Write(disk, "A/Show/queda.txt", "queda");
        Write(disk, "A/suelto.txt", "viejo suelto");
        // De ayer: con el mismo tamaño y la misma fecha sería el mismo fichero, y no se copiaría.
        foreach (var old in Directory.GetFiles(In(disk.Path, "A"), "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        }

        Directory.CreateDirectory(In(disk.Path, "A", "tipo"));
        await using var engine = TestDisk.Engine(a, b);
        await using var explorer = TestDisk.Explorer(engine);
        string[] sources = [In(a.Path, "De", "Show"), In(a.Path, "De", "suelto.txt"), In(a.Path, "De", "tipo")];
        var to = In(disk.Path, "A");
        Assert.Equal(["Show", "suelto.txt", "tipo"], (await explorer.ClashesAsync(sources, to)).Select(c => c.There.Name));

        var done = await DoneAsync(explorer.Paste(sources, to, new PasteOptions { Move = here, Existing = Enum.Parse<Existing>(existing) }));
        Assert.Equal("queda", Text(In(to, "Show", "queda.txt")));
        switch (Enum.Parse<Existing>(existing))
        {
            case Existing.KeepBoth:
                Assert.Empty(done.Failed);
                Assert.Equal(["Show (2)/Sub/y.txt", "Show (2)/solo.txt", "Show (2)/x.txt", "Show/Sub/y.txt", "Show/queda.txt", "Show/x.txt", "suelto (2).txt", "suelto.txt", "tipo (2)", "tipo/"], Tree(to));
                Assert.Equal(("viejo x", "nuevo x"), (Text(In(to, "Show", "x.txt")), Text(In(to, "Show (2)", "x.txt"))));
                break;
            case Existing.Skip:
                Assert.Empty(done.Failed);
                Assert.Equal(("viejo x", "viejo y", "nuevo solo", "viejo suelto"), (Text(In(to, "Show", "x.txt")), Text(In(to, "Show", "Sub", "y.txt")), Text(In(to, "Show", "solo.txt")), Text(In(to, "suelto.txt"))));
                Assert.Equal(here ? ["Show/Sub/y.txt", "Show/x.txt", "suelto.txt", "tipo"] : ["Show/Sub/y.txt", "Show/solo.txt", "Show/x.txt", "suelto.txt", "tipo"], Tree(In(a.Path, "De")));
                break;
            default:
                // Una carpeta no se cambia por un fichero: se dice.
                Assert.Equal(sources[2], Assert.Single(done.Failed).Path);
                Assert.Equal(("nuevo x", "nuevo y", "nuevo suelto"), (Text(In(to, "Show", "x.txt")), Text(In(to, "Show", "Sub", "y.txt")), Text(In(to, "suelto.txt"))));
                if (here)
                {
                    Assert.Equal(["tipo"], Tree(In(a.Path, "De")));
                }

                break;
        }
    }

    /// <summary>Dos con el mismo nombre, de dos carpetas: se pregunta, y ninguno desaparece sin haberlo elegido.</summary>
    [Theory]
    [InlineData(true, "KeepBoth")]
    [InlineData(true, "Skip")]
    [InlineData(true, "Replace")]
    [InlineData(false, "KeepBoth")]
    [InlineData(false, "Skip")]
    [InlineData(false, "Replace")]
    public async Task Two_with_the_same_name_end_as_asked_and_none_is_lost(bool sameDisk, string existing)
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var other = sameDisk ? a : b;
        Write(a, "Uno/foto.jpg", "primera");
        Write(other, "Dos/foto.jpg", "la segunda");
        Write(a, "Uno/Viaje/x.txt", "x primera");
        Write(a, "Uno/Viaje/solo1.txt", "solo 1");
        Write(other, "Dos/Viaje/x.txt", "x la segunda");
        Write(other, "Dos/Viaje/Sub/solo2.txt", "solo 2");
        Directory.CreateDirectory(In(a.Path, "Uno", "Viaje", "Vacía"));
        var to = Directory.CreateDirectory(In(a.Path, "Tres")).FullName;
        await using var engine = TestDisk.Engine(a, b);
        await using var explorer = TestDisk.Explorer(engine);
        string[] sources = [In(a.Path, "Uno", "foto.jpg"), In(other.Path, "Dos", "foto.jpg"), In(a.Path, "Uno", "Viaje"), In(other.Path, "Dos", "Viaje")];
        Assert.Equal(["foto.jpg", "Viaje"], (await explorer.ClashesAsync(sources, to)).Select(c => c.There.Name));

        var done = await DoneAsync(explorer.Paste(sources, to, new PasteOptions { Move = true, Existing = Enum.Parse<Existing>(existing) }));
        Assert.Empty(done.Failed);
        if (existing == "KeepBoth")
        {
            Assert.Equal(["Viaje (2)/Sub/solo2.txt", "Viaje (2)/x.txt", "Viaje/Vacía/", "Viaje/solo1.txt", "Viaje/x.txt", "foto (2).jpg", "foto.jpg"], Tree(to));
            Assert.Equal(("primera", "la segunda"), (Text(In(to, "foto.jpg")), Text(In(to, "foto (2).jpg"))));
            Assert.Equal(("x primera", "x la segunda"), (Text(In(to, "Viaje", "x.txt")), Text(In(to, "Viaje (2)", "x.txt"))));
            return;
        }

        // El que no entra se queda donde estaba, entero.
        var (stays, enters) = existing == "Skip" ? (In(other.Path, "Dos"), "primera") : (In(a.Path, "Uno"), "la segunda");
        Assert.Equal(["Viaje/Sub/solo2.txt", "Viaje/Vacía/", "Viaje/solo1.txt", "Viaje/x.txt", "foto.jpg"], Tree(to));
        Assert.Equal((enters, "x " + enters), (Text(In(to, "foto.jpg")), Text(In(to, "Viaje", "x.txt"))));
        Assert.Equal(["Viaje/x.txt", "foto.jpg"], Tree(stays));
    }

    [Fact]
    public async Task Moving_in_the_same_disk_copies_nothing_and_what_was_delivered_still_counts()
    {
        using var src = new TempDir("src");
        using var disk = new TempDir("disk");
        src.File("Show/x.bin", 1_000_000);
        Directory.CreateDirectory(In(disk.Path, "Series"));
        await using var engine = TestDisk.Engine(src, disk);
        var target = await engine.AddTargetAsync(disk.Path);
        await engine.Copy([In(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);
        await using var explorer = TestDisk.Explorer(engine);

        var done = await DoneAsync(explorer.Paste([In(disk.Path, "Show")], In(disk.Path, "Series"), _move));
        Assert.Equal((1, 0), (done.Files, done.Failed.Count));   // la carpeta, de una vez
        Assert.Equal([In("Series", "Show", "x.bin")], await target.DeliveredAsync());
        Assert.False(Directory.Exists(In(disk.Path, "Show")));
    }

    [Fact]
    public async Task What_makes_no_sense_or_is_not_there_is_said()
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        Write(a, "Show/Dentro/x.txt", "x");
        await using var engine = TestDisk.Engine(a, b);
        await using var explorer = TestDisk.Explorer(engine);
        var show = In(a.Path, "Show");
        Assert.Throws<ArgumentException>(() => explorer.Paste([show], show));
        Assert.Throws<ArgumentException>(() => explorer.Paste([show], In(show, "Dentro"), _move));
        Assert.Throws<ArgumentException>(() => explorer.Paste([a.Path], b.Path));
        Assert.Throws<ArgumentException>(() => explorer.Paste([], b.Path));
        Assert.Throws<ArgumentException>(() => explorer.Paste([show], "Fotos"));
        Assert.Equal([show], (await DoneAsync(explorer.Paste([show], In(b.Path, "no está")))).Failed.Select(f => f.Path));
        // Lo que falta no detiene lo demás.
        var done = await DoneAsync(explorer.Paste([In(a.Path, "no está.txt"), show], b.Path));
        Assert.Equal((1, "no está.txt"), (done.Files, Path.GetFileName(Assert.Single(done.Failed).Path)));
        Assert.Equal(["Show/Dentro/x.txt"], Tree(b.Path));
    }

    [Fact]
    public async Task Cancelled_it_ends_when_it_has_really_stopped_and_a_moved_source_stays()
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 5; i++)
        {
            a.File($"Show/{i}.bin", 1_000_000, seed: i);
        }

        await using var engine = TestDisk.Engine(a, b);
        var target = await engine.AddTargetAsync(b.Path);
        target.Pause();
        await using var explorer = TestDisk.Explorer(engine);
        var operation = explorer.Paste([In(a.Path, "Show")], b.Path, _move);
        while (await target.WorkCountAsync() < 5)
        {
            await Task.Delay(10, Ct);
        }

        operation.Cancel();
        var done = await DoneAsync(operation);
        Assert.Equal((true, 0, 0), (done.Cancelled, done.Files, done.Failed.Count));
        Assert.Equal(5, Assertions.Files(a.Path).Count);
        Assert.DoesNotContain(Assertions.Files(b.Path), f => f.EndsWith(".xpart", StringComparison.Ordinal));
        Assert.Empty(explorer.Operations);
    }

    [Fact]
    public async Task Links_to_folders_are_not_followed()
    {
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        Write(a, "Lejos/x.txt", "x");
        Write(a, "Show/y.txt", "y");
        try
        {
            Directory.CreateSymbolicLink(In(a.Path, "Show", "vuelta"), a.Path);
        }
        catch (IOException) when (OperatingSystem.IsWindows()) { Assert.Skip("Windows no deja crear enlaces sin permiso"); }
        await using var engine = TestDisk.Engine(a, b);
        await using var explorer = TestDisk.Explorer(engine);
        var done = await DoneAsync(explorer.Paste([In(a.Path, "Show")], b.Path, _move));
        Assert.Equal(In(a.Path, "Show", "vuelta"), Assert.Single(done.Failed).Path);
        Assert.Equal(["Show/y.txt"], Tree(b.Path));
        Assert.True(File.Exists(In(a.Path, "Lejos", "x.txt")));
    }
}
