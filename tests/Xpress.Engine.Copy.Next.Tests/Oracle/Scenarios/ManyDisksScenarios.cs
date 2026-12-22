namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F2 — Varios discos a la vez (plan §5): lo que llega a cada disco, sea cual sea su configuración.
/// Cuántas veces se lee el origen y quién espera a quién se prueba en las reglas del reparto
/// (<c>Features/DispatchTests</c>), que es donde se decide.
/// </summary>
public sealed class ManyDisksScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Pequeños, medianos y grandes en subcarpetas (más de un trozo compartido: 7 MB).</summary>
    private static string MakeMix(TempDir dir)
    {
        for (var i = 0; i < 25; i++) dir.File($"Mix/small/{i:00}.txt", 1_000 + i * 997, seed: i);
        dir.File("Mix/medium/a.bin", 2 * 1024 * 1024 + 5, seed: 100);
        dir.File("Mix/medium/b.bin", 1024 * 1024, seed: 101);
        dir.File("Mix/big/movie.mkv", 16 * 1024 * 1024 + 321, seed: 102);
        dir.File("Mix/big/other.mkv", 9 * 1024 * 1024, seed: 103);
        return Path.Combine(dir.Path, "Mix");
    }

    // Flujo 1: tres USB. CopyTests.Defaults_copy_a_folder_to_two_targets (con tres).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_same_folder_lands_whole_on_three_disks(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        var mix = MakeMix(src);

        await using var engine = engines.Create();
        var targets = new[] { await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path), await engine.AddTargetAsync(c.Path) };
        var outcome = await engine.Copy([mix], targets).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(29 * 3, 0, 0, 0), outcome);
        foreach (var dst in new[] { a, b, c })
        {
            Assertions.SameTree(mix, Path.Combine(dst.Path, "Mix"));
            Assertions.NoPartials(dst.Path);
        }
    }

    // Flujo 3: memoria aislada. SmallFileCopyTests.Isolated_targets_keep_their_own_reading_and_writing.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Shared_and_isolated_disks_get_the_same(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var shared = new TempDir("shared");
        using var isolated = new TempDir("isolated");
        var mix = MakeMix(src);

        await using var engine = engines.Create();
        var targets = new[] { await engine.AddTargetAsync(shared.Path), await engine.AddTargetAsync(isolated.Path, new TargetSetup { Isolated = true }) };
        var outcome = await engine.Copy([mix], targets).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(29 * 2, 0, 0, 0), outcome);
        Assertions.SameTree(mix, Path.Combine(shared.Path, "Mix"));
        Assertions.SameTree(mix, Path.Combine(isolated.Path, "Mix"));
        Assertions.NoPartials(shared.Path);
        Assertions.NoPartials(isolated.Path);
    }

    // Flujo 4: los pequeños por el lector o cada disco los suyos. SmallFileCopyTests (lo que llega).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Small_files_land_the_same_copied_direct_or_through_the_reader(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var direct = new TempDir("direct");
        using var through = new TempDir("through");
        using var limit = new TempDir("limit");
        var mix = MakeMix(src);

        await using var engine = engines.Create();
        var targets = new[]
        {
            await engine.AddTargetAsync(direct.Path),
            await engine.AddTargetAsync(through.Path, new TargetSetup { SmallFilesShared = true }),
            await engine.AddTargetAsync(limit.Path, new TargetSetup { SmallFileLimit = 3_000 }),
        };
        var outcome = await engine.Copy([mix], targets).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(29 * 3, 0, 0, 0), outcome);
        foreach (var dst in new[] { direct, through, limit })
        {
            Assertions.SameTree(mix, Path.Combine(dst.Path, "Mix"));
            Assertions.NoPartials(dst.Path);
        }
    }

    // Flujo 6 (en un volumen): dos tiradas seguidas a los mismos discos comparten lector sin pisarse.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Two_throws_at_once_to_the_same_disks_both_land(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var mix = MakeMix(src);
        src.File("Other/x.bin", 8 * 1024 * 1024 + 1, seed: 7);
        src.File("Other/y.txt", 10, seed: 8);

        await using var engine = engines.Create();
        var targets = new[] { await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path) };
        var first = engine.Copy([mix], targets);
        var second = engine.Copy([Path.Combine(src.Path, "Other")], targets);

        Assert.Equal(new Outcome(29 * 2, 0, 0, 0), await first.Completion.WaitAsync(Timeout, Ct));
        Assert.Equal(new Outcome(2 * 2, 0, 0, 0), await second.Completion.WaitAsync(Timeout, Ct));
        foreach (var dst in new[] { a, b })
        {
            Assertions.SameTree(mix, Path.Combine(dst.Path, "Mix"));
            Assertions.SameTree(Path.Combine(src.Path, "Other"), Path.Combine(dst.Path, "Other"));
            Assertions.NoPartials(dst.Path);
        }
    }

    // El mismo fichero a dos sitios del mismo disco (la carpeta y, suelto, uno de los suyos). El nuevo se
    // colgaba: los dos carriles iban en la misma lectura y se esperaban entre ellos (lo encontró el caos).
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task The_same_file_to_two_places_of_the_same_disk_never_hangs(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var big = src.File("Show/grande.bin", 20 * 1024 * 1024, seed: 1);
        await using var engine = engines.Create(new EngineSetup { SharedChunk = 64 * 1024, Memory = new MemorySetup { SharedRam = 1024 * 1024, KeepFreeRam = 0 } });
        TargetRef[] targets = [await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path)];
        engine.PauseAll();
        var every = new CopySetup { Repeats = Repeated.CopyEveryPath };
        var folder = engine.Copy([Path.GetDirectoryName(big)!], targets, every);
        var loose = engine.Copy([big], targets, every);
        await Task.Delay(300, Ct);
        engine.ResumeAll();

        await Task.WhenAll(folder.Completion, loose.Completion).WaitAsync(TimeSpan.FromSeconds(30), Ct);
        foreach (var root in new[] { a.Path, b.Path })
        {
            Assertions.SameFile(big, Path.Combine(root, "Show", "grande.bin"));
            Assertions.SameFile(big, Path.Combine(root, "grande.bin"));
        }
    }

    // Lo que el usuario dice que es pequeño lo es también para quien escribe: se copia de una vez. En el viejo, y antes
    // aquí, el límite de la copia era siempre 1 MB.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_small_file_limit_reaches_the_one_who_writes(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("grande.bin", 9_000_000);
        async Task<int> WritesAsync(long limit, string name)
        {
            var tap = new IoTap();
            await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup { Tap = tap });
            var target = await engine.AddTargetAsync(Directory.CreateDirectory(Path.Combine(dst.Path, name)).FullName, new TargetSetup { Isolated = isolated, SmallFileLimit = limit });
            await engine.Copy([file], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
            Assertions.SameFile(file, Path.Combine(dst.Path, name, "grande.bin"));
            return tap.Writes;
        }
        Assert.Equal(1, await WritesAsync(20_000_000, "entero"));
        Assert.True(await WritesAsync(1_000_000, "trozos") > 1);
    }

    // Un fichero para varios discos se lee una sola vez, también al empezar, cuando a cada uno se le deja su marca.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_file_for_three_new_disks_is_read_once(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        const int Chunk = 64 * 1024;
        var file = src.File("grande.bin", 100L * Chunk);
        for (var round = 0; round < 5; round++)
        {
            var tap = new IoTap();
            await using var engine = engines.Create(new EngineSetup { SharedChunk = Chunk, Tap = tap });
            List<TargetRef> targets = [];
            foreach (var disk in new[] { a, b, c })
                targets.Add(await engine.AddTargetAsync(Directory.CreateDirectory(Path.Combine(disk.Path, $"{round}")).FullName, new TargetSetup { SmallFilesShared = true }));
            var outcome = await engine.Copy([file], targets).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
            Assert.Equal(new Outcome(3, 0, 0, 0), outcome);
            Assert.Equal(100, tap.Reads);
        }
    }

    // Un disco tiene además pequeños suyos: el grande se sigue leyendo una sola vez para los dos.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Small_files_of_one_disk_do_not_make_the_big_one_be_read_again(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        const int Chunk = 64 * 1024;
        var big = src.File("z.bin", 60L * Chunk);
        List<string> small = [.. Enumerable.Range(0, 20).Select(i => src.File($"p{i:00}.bin", 1_000, seed: i))];
        var tap = new IoTap();
        await using var engine = engines.Create(new EngineSetup { SharedChunk = Chunk, Tap = tap });
        var (one, two) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
        engine.PauseAll();
        List<IJobUnderTest> jobs = [engine.Copy(small, [one]), engine.Copy([big], [one, two])];
        while (await engine.WorkCountAsync(one) < 21 || await engine.WorkCountAsync(two) < 1) await Task.Delay(10, TestContext.Current.CancellationToken);
        engine.ResumeAll();
        foreach (var job in jobs) Assert.Equal(0, (await job.Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken)).Failed);
        Assert.Equal(60 + small.Count, tap.Reads);
    }
}
