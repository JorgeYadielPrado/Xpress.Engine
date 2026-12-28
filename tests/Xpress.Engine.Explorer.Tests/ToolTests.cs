using Xpress.Engine.Copy.Tests;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Tools;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Las herramientas para muchos archivos.</summary>
public sealed class ToolTests
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static readonly DateTime _day = new(2024, 3, 5, 12, 0, 0, DateTimeKind.Utc);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string In(params string[] parts) => Path.Combine(parts);

    private static string Put(TempDir dir, string path, string text, DateTime? date = null)
    {
        var full = In(dir.Path, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        File.SetLastWriteTimeUtc(full, date ?? _day);
        return full;
    }

    /// <summary>Los ficheros de una carpeta con lo que tienen dentro.</summary>
    private static string Tree(string folder) => string.Join(' ', Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(f => $"{Path.GetRelativePath(folder, f).Replace('\\', '/')}={File.ReadAllText(f)}").Order(StringComparer.Ordinal));

    [Theory]
    [InlineData("Mamá en la Playa.jpg", "playa MAMA", true)]
    [InlineData("Playa.jpg", "playa mama", false)]
    [InlineData("Cap 01.mkv", "*.mkv; *.avi", true)]
    [InlineData("Cap 01.mkv.txt", "*.mkv; *.avi", false)]
    [InlineData("Canción.MP3", "cancion.*", true)]
    [InlineData("Muestra.mkv", "*.mkv | *muestra*", false)]
    [InlineData("LEEME", "*.*", true)]
    [InlineData("LEEME", "* | *.*", false)]
    [InlineData("a1.txt", "a?.txt", true)]
    [InlineData("a10.txt", "a?.txt", false)]
    public void Names_are_picked_by_words_or_by_pattern(string name, string pattern, bool yes) => Assert.Equal(yes, FileTools.IsMatch(name, pattern));

    [Fact]
    public void Each_rule_gives_its_name()
    {
        Assert.Equal("Vacaciones 001.JPG", Name("IMG_1.JPG", new() { Template = "Vacaciones {n:000}" }));
        Assert.Equal("2024-03-05 a.txt", Name("a.txt", new() { Template = "{date} {name}" }));
        Assert.Equal("Show 12.mkv", Name("x.mkv", new() { Template = "{folder} {n}", Start = 10, Step = 2 }, index: 1));
        Assert.Equal("Hola Mundo.txt", Name("hola_mundo.txt", new() { Find = "_", Replace = " ", Case = NameCase.Title }));
        Assert.Equal("a$1.txt", Name("aX.txt", new() { Find = "x", Replace = "$1" }));   // sin expresión, tal cual
        Assert.Equal("aX.txt", Name("aX.txt", new() { Find = "x", Replace = "", MatchCase = true }));
        Assert.Equal("1x02 Serie.mkv", Name("Serie s01e02.mkv", new() { Find = @"(\w+) s0(\d)e(\d+)", Replace = "$2x$3 $1", IsRegex = true }));
        Assert.Equal("a.jpg", Name("a.jpeg", new() { Extension = "jpg" }));
        Assert.Equal("Notas 1.gitignore", Name(".gitignore", new() { Template = "Notas {n}{name}" }));
        Assert.Equal("", Name("aaa.txt", new() { Find = "a" }));
        Assert.Throws<ArgumentException>(() => new RenameRules(new() { Find = "(", IsRegex = true }));

        static string Name(string name, RenameRule rule, int index = 0) => new RenameRules(rule).NameOf(new Item(In(Path.GetTempPath(), "Show", name), false, 1, _day, false), index);
    }

    [Fact]
    public async Task Many_names_are_previewed_and_changed_and_the_session_follows_them()
    {
        using var src = new TempDir("src");
        using var dir = new TempDir("disk");
        for (var i = 1; i <= 3; i++)
        {
            Put(src, $"Show/{i}.bin", $"{i}");
        }

        await using var engine = TestDisk.Engine(src, dir);
        var target = await engine.AddTargetAsync(dir.Path);
        await engine.Copy([In(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);
        await using var explorer = TestDisk.Explorer(engine);
        var show = In(dir.Path, "Show");
        Put(dir, "Show/Cap 9.bin", "otro");

        // En redondo: el 1 pasa a ser el 2, el 2 el 3 y el 3 el 1.
        await Run([new(In(show, "1.bin"), "2.bin"), new(In(show, "2.bin"), "3.bin"), new(In(show, "3.bin"), "1.bin")], 3);
        Assert.Equal("1.bin=3 2.bin=1 3.bin=2 Cap 9.bin=otro", Tree(show));
        Assert.Equal([In("Show", "1.bin"), In("Show", "2.bin"), In("Show", "3.bin")], (await target.DeliveredAsync()).Order());

        // En cadena, con uno que choca con otro que no se toca.
        var steps = await explorer.Tools.PreviewRenameAsync([.. Enumerable.Range(1, 3).Select(i => In(show, $"{i}.bin"))], new() { Template = "Cap {n}", Start = 8 });
        Assert.Equal([null, "«Cap 9.bin» ya existe.", null], steps.Select(s => s.Problem is null ? null : "«Cap 9.bin» ya existe."));
        await Run(steps, 2);
        Assert.Equal("2.bin=1 Cap 10.bin=2 Cap 8.bin=3 Cap 9.bin=otro", Tree(show));
        Assert.Equal([In("Show", "2.bin"), In("Show", "Cap 10.bin"), In("Show", "Cap 8.bin")], (await target.DeliveredAsync()).Order(StringComparer.Ordinal));

        async Task Run(IReadOnlyList<RenameStep> todo, int done)
        {
            var result = await explorer.Tools.Rename(todo).Completion.WaitAsync(_timeout, Ct);
            Assert.Empty(result.Failed);
            Assert.Equal(done, result.Files);
        }
    }

    [Fact]
    public async Task A_folder_and_what_is_in_it_can_be_renamed_together_and_what_fails_keeps_its_name()
    {
        using var dir = new TempDir("disk");
        var (a, b, inside) = (Put(dir, "a.txt", "a"), Put(dir, "b.txt", "b"), Put(dir, "Fotos/uno.jpg", "1"));
        await using var engine = TestDisk.Engine(dir);
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Equal(2, (await explorer.Tools.Rename([new(In(dir.Path, "Fotos"), "FOTOS 2024"), new(inside, "dos.jpg")]).Completion.WaitAsync(_timeout, Ct)).Files);
        Assert.Equal("FOTOS 2024/dos.jpg=1 a.txt=a b.txt=b", Tree(dir.Path));

        // Los dos quieren el mismo nombre: el segundo se queda como estaba.
        var clash = await explorer.Tools.PreviewRenameAsync([a, b], new() { Template = "igual" });
        Assert.Equal([true, false], clash.Select(s => s.Problem is null));
        // Uno que no cambia se queda con su nombre, aunque otro lo quiera.
        var chain = await explorer.Tools.PreviewRenameAsync([a, b], new() { Find = "^a$|^b$", IsRegex = true, Template = "b", Extension = "txt" });
        Assert.Equal([false, true], chain.Select(s => s.Problem is null));
        // Con los nombres ya decididos se avisa de lo mismo.
        var given = await explorer.Tools.CheckRenameAsync([new(a, "igual.txt"), new(b, "IGUAL.txt"), new(In(dir.Path, "no está.txt"), "c.txt")]);
        Assert.Equal([true, false, false], given.Select(s => s.Problem is null));
        Assert.Equal([false, true], (await explorer.Tools.CheckRenameAsync([new(a, ""), new(b, " a.txt ")])).Select(s => s.NewName == "a.txt"));
        var late = await explorer.Tools.Rename([new(a, "b.txt")]).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(a, Assert.Single(late.Failed).Path);
        Assert.Equal("FOTOS 2024/dos.jpg=1 a.txt=a b.txt=b", Tree(dir.Path));
    }

    [Fact]
    public async Task Two_folders_are_compared_and_made_equal()
    {
        using var left = new TempDir("left");
        using var right = new TempDir("right");
        Put(left, "igual.txt", "x");
        Put(right, "igual.txt", "x", _day.AddSeconds(1));   // FAT redondea
        Put(left, "Dentro/nuevo.txt", "nuevo", _day.AddDays(1));
        Put(right, "Dentro/nuevo.txt", "viejo");
        Put(left, "Dentro/raro.txt", "largo");
        Put(right, "Dentro/raro.txt", "corto!");
        Put(left, "Solo A/a.txt", "a");
        Put(right, "Solo B/b.txt", "b");
        Put(left, "choca", "fichero");
        Put(right, "choca/c.txt", "carpeta");
        await using var engine = TestDisk.Engine(left, right);
        await using var explorer = TestDisk.Explorer(engine);

        var found = await explorer.Tools.CompareAsync(left.Path, right.Path, cancel: Ct);
        Assert.Equal("choca:Clash Dentro:Same Dentro/nuevo.txt:LeftNewer Dentro/raro.txt:Different igual.txt:Same Solo A:OnlyLeft Solo B:OnlyRight",
            string.Join(' ', found.All.Select(d => $"{d.Path.Replace('\\', '/')}:{d.Kind}")));

        // A los dos lados: lo dudoso no se toca, y no se borra nada.
        var both = await explorer.Tools.Sync(found, FileTools.PlanSync(found, SyncWay.Both, deleteExtra: true)).Completion.WaitAsync(_timeout, Ct);
        Assert.Empty(both.Failed);
        Assert.Equal("Dentro/nuevo.txt=nuevo Dentro/raro.txt=largo Solo A/a.txt=a Solo B/b.txt=b choca=fichero igual.txt=x", Tree(left.Path));
        Assert.Equal("Dentro/nuevo.txt=nuevo Dentro/raro.txt=corto! Solo A/a.txt=a Solo B/b.txt=b choca/c.txt=carpeta igual.txt=x", Tree(right.Path));

        // La derecha como la izquierda, borrando lo que sobra.
        Put(right, "Sobra/s.txt", "s");
        found = await explorer.Tools.CompareAsync(left.Path, right.Path, cancel: Ct);
        await explorer.Tools.Sync(found, FileTools.PlanSync(found, SyncWay.ToRight, deleteExtra: true)).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal("Dentro/nuevo.txt=nuevo Dentro/raro.txt=largo Solo A/a.txt=a Solo B/b.txt=b choca/c.txt=carpeta igual.txt=x", Tree(right.Path));
        await Assert.ThrowsAsync<ArgumentException>(() => explorer.Tools.CompareAsync(left.Path, In(left.Path, "Dentro"), cancel: Ct));
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => explorer.Tools.CompareAsync(left.Path, In(right.Path, "no está"), cancel: Ct));
    }

    [Fact]
    public async Task By_content_the_date_does_not_matter()
    {
        using var left = new TempDir("left");
        using var right = new TempDir("right");
        Put(left, "a.txt", "hola");
        Put(right, "a.txt", "hola", _day.AddDays(3));
        Put(left, "b.txt", "hola");
        Put(right, "b.txt", "hol4");
        await using var engine = TestDisk.Engine(left, right);
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Equal([DifferenceKind.RightNewer, DifferenceKind.Same], (await explorer.Tools.CompareAsync(left.Path, right.Path, cancel: Ct)).All.Select(d => d.Kind));
        Assert.Equal([DifferenceKind.Same, DifferenceKind.Different], (await explorer.Tools.CompareAsync(left.Path, right.Path, new() { Contents = true }, cancel: Ct)).All.Select(d => d.Kind));
    }

    // Si no se puede mirar en un lado, lo del otro no sobra: igualar lo borraría.
    [Fact]
    public async Task Where_one_side_cannot_be_looked_at_nothing_is_taken_for_missing()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("los permisos van de otra forma");
            return;
        }
        using var left = new TempDir("left");
        using var right = new TempDir("right");
        Put(left, "Fotos/a.jpg", "a");
        Put(right, "Fotos/a.jpg", "a");
        await using var engine = TestDisk.Engine(left, right);
        await using var explorer = TestDisk.Explorer(engine);
        File.SetUnixFileMode(In(left.Path, "Fotos"), UnixFileMode.None);
        try
        {
            var found = await explorer.Tools.CompareAsync(left.Path, right.Path, cancel: Ct);
            Assert.Equal([DifferenceKind.Unread], found.All.Select(d => d.Kind));
            Assert.Equal([SyncAction.Leave], FileTools.PlanSync(found, SyncWay.ToRight, deleteExtra: true).Select(s => s.Action));
        }
        finally
        {
            File.SetUnixFileMode(In(left.Path, "Fotos"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task Repeated_files_are_found_whatever_they_are_called()
    {
        using var one = new TempDir("one");
        using var other = new TempDir("other");
        var big = new string('x', 200_000);
        Put(one, "a.txt", "hola");
        Put(one, "Copia/b.md", "hola");
        Put(other, "c", "hola");
        Put(one, "distinto.txt", "adio");
        Put(one, "g1", big + "1");
        Put(other, "g2", big + "1");
        Put(other, "g3", big + "2");   // empieza igual y ocupa lo mismo
        Put(one, "vacio1", "");
        Put(one, "vacio2", "");
        await using var engine = TestDisk.Engine(one, other);
        await using var explorer = TestDisk.Explorer(engine);
        var found = await explorer.Tools.FindDuplicatesAsync([one.Path, other.Path], cancel: Ct);
        Assert.Empty(found.Unread);
        Assert.Equal(["g1 g2", "a.txt b.md c"], found.Groups.Select(g => string.Join(' ', g.Files.Select(f => f.Name).Order())));
        Assert.Equal([200_001, 8], found.Groups.Select(g => g.Spare));
    }

    [Fact]
    public async Task Checksums_are_the_known_ones_and_a_saved_list_tells_what_changed()
    {
        using var dir = new TempDir("disk");
        Put(dir, "abc.txt", "abc");
        Put(dir, "Dentro/ñu.txt", "");
        File.WriteAllBytes(In(dir.Path, "grande.bin"), new byte[Content.Chunk * 2 + 5]);
        await using var engine = TestDisk.Engine(dir);
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Equal("900150983cd24fb0d6963f7d28e17f72", (await explorer.Tools.ChecksumAsync([In(dir.Path, "abc.txt")], ChecksumKind.Md5, cancel: Ct)).Single().Value);

        var sums = await explorer.Tools.ChecksumAsync([dir.Path], cancel: Ct);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", sums.Single(s => s.Path.EndsWith("abc.txt", StringComparison.Ordinal)).Value);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(new byte[Content.Chunk * 2 + 5])), sums.Single(s => s.Path.EndsWith("grande.bin", StringComparison.Ordinal)).Value);
        var list = Put(dir, "sumas.sha256", "# hecho por xpress\r\n" + FileTools.ChecksumText(sums, dir.Path) + "MD5 (abc.txt) = 900150983cd24fb0d6963f7d28e17f72\n");
        Assert.All(await explorer.Tools.CheckAsync(list, cancel: Ct), f => Assert.True(f.IsRight, f.Path));

        Put(dir, "abc.txt", "abd");
        TestDisk.MustBeTemporary(In(dir.Path, "Dentro", "ñu.txt"));
        File.Delete(In(dir.Path, "Dentro", "ñu.txt"));
        var after = await explorer.Tools.CheckAsync(list, cancel: Ct);
        Assert.Equal([("abc.txt", false), ("ñu.txt", true), ("abc.txt", false)], after.Where(f => !f.IsRight).Select(f => (Path.GetFileName(f.Path), f.Problem is not null)));
        await Assert.ThrowsAsync<ArgumentException>(() => explorer.Tools.CheckAsync(In(dir.Path, "abc.txt"), cancel: Ct));
    }

    [Fact]
    public async Task Everything_inside_shows_in_one_list()
    {
        using var dir = new TempDir("disk");
        foreach (var file in new[] { "b.txt", "x/a.txt", "x/y/c.avi" })
        {
            Put(dir, file, file);
        }

        dir.Hidden("x/.oculto", 5);
        await using var engine = TestDisk.Engine(dir);
        await using var explorer = TestDisk.Explorer(engine);
        Assert.Equal(["a.txt", "b.txt", "c.avi"], (await explorer.FlattenAsync(dir.Path, cancel: Ct)).Entries.Select(e => e.Name));
        Assert.Equal(["b.txt", "a.txt"], (await explorer.FlattenAsync(dir.Path, new() { Filter = "*.txt", Descending = true }, Ct)).Entries.Select(e => e.Name));
    }
}
