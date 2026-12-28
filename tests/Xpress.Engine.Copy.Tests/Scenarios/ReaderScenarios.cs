using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Los discos de origen: pausar y cancelar lo que se lee de uno, leer varios a la vez, que otro disco ayude y cambiarlo por otro.
/// </summary>
public sealed class ReaderScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static readonly DateTime _day = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TargetSetup _byReader = new() { SmallFilesShared = true };
    private static readonly string[] _shows = ["A", "B", "C"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Write(TempDir dir, string relative, int seed, long size = 200_000)
    {
        var file = dir.File(relative, size, seed);
        File.SetLastWriteTimeUtc(file, _day);
        return file;
    }

    /// <summary>Dos discos de origen distintos, y uno con copia del primero en una carpeta suya.</summary>
    private sealed class Disks : IDisposable
    {
        private readonly ConcurrentQueue<string> _reads = new();
        private readonly ConcurrentDictionary<string, int> _busy = new();

        public TempDir D { get; } = new("D");
        public TempDir E { get; } = new("E");
        public TempDir G { get; } = new("G");
        public IReadOnlyList<TempDir> Targets { get; } = [new("a"), new("b"), new("c")];

        /// <summary>Cuánto tarda cada lectura de un disco.</summary>
        public Func<string, TimeSpan>? Slow { get; init; }

        /// <summary>Lo que se hace al leer de un fichero.</summary>
        public Action<string>? OnRead { get; set; }

        /// <summary>Lo más que se leyó a la vez de cada disco.</summary>
        public ConcurrentDictionary<string, int> Most { get; } = new();

        /// <summary>Los ficheros de los que se leyó, por trozo.</summary>
        public IEnumerable<string> Reads => _reads;

        public int ReadsOf(TempDir disk) => _reads.Count(p => VolumeOf(p) == disk.Path);

        public string VolumeOf(string path) => new[] { D, E, G }.FirstOrDefault(x => path.StartsWith(x.Path, StringComparison.Ordinal))?.Path ?? "/";

        public EngineSetup Setup => new()
        {
            SharedChunk = 64 * 1024,
            VolumeOf = VolumeOf,
            Tap = new IoTap
            {
                BeforeReadOf = async path =>
                {
                    var disk = VolumeOf(path);
                    _reads.Enqueue(path);
                    var now = _busy.AddOrUpdate(disk, 1, (_, n) => n + 1);
                    Most.AddOrUpdate(disk, now, (_, most) => Math.Max(most, now));
                    try
                    {
                        OnRead?.Invoke(path);
                        if (Slow?.Invoke(disk) is { } wait)
                        {
                            await Task.Delay(wait, Ct);
                        }
                    }
                    finally { _busy.AddOrUpdate(disk, 0, (_, n) => n - 1); }
                },
            },
        };

        public void Dispose()
        {
            foreach (var dir in Targets.Concat([D, E, G]))
            {
                dir.Dispose();
            }
        }
    }

    /// <summary>Tres series en D, y las mismas en G/Copias.</summary>
    private static Disks Copies(int files, TimeSpan? slowD = null, bool inG = true)
    {
        Disks disks = null!;
        disks = new Disks { Slow = slowD is { } wait ? disk => disk == disks.D.Path ? wait : TimeSpan.Zero : null };
        foreach (var show in _shows)
        {
            for (var i = 0; i < files; i++)
            {
                Write(disks.D, $"{show}/{show}{i}.bin", show[0] * 100 + i);
                if (inG)
                {
                    Write(disks.G, $"Copias/{show}/{show}{i}.bin", show[0] * 100 + i);
                }
            }
        }

        return disks;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(10, Ct);
        }
    }

    private static Task QueuedAsync(IEngineUnderTest engine, TargetRef target, int files) =>
        WaitUntilAsync(async () => await engine.WorkCountAsync(target) == files, $"{files} en cola");

    /// <summary>Cada serie a su disco, todo en cola y en pausa.</summary>
    private static async Task<(List<TargetRef> Targets, List<IJobUnderTest> Jobs)> EachShowAsync(IEngineUnderTest engine, Disks disks, int files, CopySetup? setup = null)
    {
        engine.PauseAll();
        var targets = new List<TargetRef>();
        var jobs = new List<IJobUnderTest>();
        foreach (var (show, i) in _shows.Select((s, i) => (s, i)))
        {
            targets.Add(await engine.AddTargetAsync(disks.Targets[i].Path, _byReader));
            jobs.Add(engine.Copy([Path.Combine(disks.D.Path, show)], [targets[i]], setup));
        }
        foreach (var target in targets)
        {
            await QueuedAsync(engine, target, files);
        }

        return (targets, jobs);
    }

    private static async Task AllCopiedAsync(Disks disks, IReadOnlyList<IJobUnderTest> jobs, int files)
    {
        foreach (var job in jobs)
        {
            Assert.Equal(new Outcome(files, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        }

        foreach (var (show, i) in _shows.Select((s, i) => (s, i)))
        {
            Assertions.SameTree(Path.Combine(disks.G.Path, "Copias", show), Path.Combine(disks.Targets[i].Path, show));
        }
    }

    // ───────── pausar y cancelar ─────────

    [Fact]
    public async Task Cancelling_a_reader_cancels_only_its_files()
    {
        using var disks = new Disks();
        for (var i = 0; i < 5; i++)
        {
            Write(disks.D, $"A/a{i}.bin", 100 + i);
            Write(disks.E, $"B/b{i}.bin", 200 + i);
        }
        await using var engine = Engines.Create(disks.Setup);
        engine.PauseAll();
        var target = await engine.AddTargetAsync(disks.Targets[0].Path);
        var fromD = engine.Copy([Path.Combine(disks.D.Path, "A")], [target]);
        var fromE = engine.Copy([Path.Combine(disks.E.Path, "B")], [target]);
        await QueuedAsync(engine, target, 10);

        Assert.Equal(5, await engine.CancelReaderAsync(disks.D.Path));
        Assert.Equal(0, await engine.CancelReaderAsync(disks.D.Path));
        engine.ResumeAll();

        Assert.Equal(new Outcome(0, 0, 0, 5), await fromD.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(new Outcome(5, 0, 0, 0), await fromE.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal([.. Enumerable.Range(0, 5).Select(i => $"B/b{i}.bin")], Assertions.Files(disks.Targets[0].Path));
    }

    // Lo que ya leía termina entero; no empieza nada más de ese disco, y el otro sigue.
    [Fact]
    public async Task A_paused_reader_starts_nothing_while_another_goes_on()
    {
        using var disks = new Disks();
        for (var i = 0; i < 4; i++)
        {
            Write(disks.D, $"A/a{i}.bin", 100 + i);
            Write(disks.E, $"B/b{i}.bin", 200 + i);
        }
        await using var engine = Engines.Create(disks.Setup);
        disks.OnRead = path =>
        {
            if (disks.VolumeOf(path) == disks.D.Path)
            {
                engine.PauseReader(disks.D.Path);
            }
        };
        var (a, b) = (await engine.AddTargetAsync(disks.Targets[0].Path, _byReader), await engine.AddTargetAsync(disks.Targets[1].Path, _byReader));
        var fromD = engine.Copy([Path.Combine(disks.D.Path, "A")], [a]);
        var fromE = engine.Copy([Path.Combine(disks.E.Path, "B")], [b]);

        Assert.Equal(new Outcome(4, 0, 0, 0), await fromE.Completion.WaitAsync(_timeout, Ct));
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(a)).Count == 1, "termina el que leía");
        await Task.Delay(200, Ct);
        Assert.Single(disks.Reads.Where(p => disks.VolumeOf(p) == disks.D.Path).Distinct());
        Assert.False(fromD.Completion.IsCompleted);

        disks.OnRead = null;
        engine.ResumeReader(disks.D.Path);
        Assert.Equal(new Outcome(4, 0, 0, 0), await fromD.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(Path.Combine(disks.D.Path, "A"), Path.Combine(disks.Targets[0].Path, "A"));
    }

    // También lo que cada destino copia por su cuenta: los pequeños y lo de un aislado. Lo de otro disco sigue.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paused_reader_also_stops_what_each_target_reads_by_itself(bool isolated)
    {
        using var disks = new Disks();
        for (var i = 0; i < 100; i++)
        {
            Write(disks.D, $"A/e{i:000}.bin", 100 + i, size: 1_000);
        }

        Write(disks.E, "B/x.bin", 1, size: 1_000);
        await using var engine = Engines.Create(disks.Setup);
        var target = await engine.AddTargetAsync(disks.Targets[0].Path, new TargetSetup { Isolated = isolated });
        engine.PauseReader(disks.D.Path);
        var fromD = engine.Copy([Path.Combine(disks.D.Path, "A")], [target]);
        await QueuedAsync(engine, target, 100);

        Assert.Equal(new Outcome(1, 0, 0, 0), await engine.Copy([Path.Combine(disks.E.Path, "B")], [target]).Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(0, disks.ReadsOf(disks.D));

        engine.ResumeReader(disks.D.Path);
        Assert.Equal(new Outcome(100, 0, 0, 0), await fromD.Completion.WaitAsync(_timeout, Ct));
    }

    // ───────── leer varios a la vez, y que otro disco ayude ─────────

    [Fact]
    public async Task Several_files_are_read_at_once_only_if_asked()
    {
        using var disks = Copies(4, slowD: TimeSpan.FromMilliseconds(20));
        await using var engine = Engines.Create(disks.Setup);
        engine.SetParallel(disks.D.Path, 3);
        var (_, jobs) = await EachShowAsync(engine, disks, 4);
        engine.ResumeAll();
        await AllCopiedAsync(disks, jobs, 4);
        Assert.InRange(disks.Most[disks.D.Path], 2, 3);

        using var alone = Copies(4, slowD: TimeSpan.FromMilliseconds(5));
        await using var second = Engines.Create(alone.Setup);
        (_, jobs) = await EachShowAsync(second, alone, 4);
        second.ResumeAll();
        await AllCopiedAsync(alone, jobs, 4);
        Assert.Equal(1, alone.Most[alone.D.Path]);
    }

    // Su único destino ya tiene qué escribir: leer doble no sirve.
    [Fact]
    public async Task With_one_target_it_never_reads_twice_at_once()
    {
        using var disks = Copies(4, slowD: TimeSpan.FromMilliseconds(5));
        await using var engine = Engines.Create(disks.Setup);
        engine.SetParallel(disks.D.Path, 4);
        var target = await engine.AddTargetAsync(disks.Targets[0].Path, _byReader);
        var job = engine.Copy([.. _shows.Select(s => Path.Combine(disks.D.Path, s))], [target]);
        Assert.Equal(new Outcome(12, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(1, disks.Most[disks.D.Path]);
    }

    [Fact]
    public async Task A_helper_reads_part_of_the_work()
    {
        using var disks = Copies(6, slowD: TimeSpan.FromMilliseconds(20));
        await using var engine = Engines.Create(disks.Setup);
        var (_, jobs) = await EachShowAsync(engine, disks, 6);

        Assert.Equal((18, Path.Combine(disks.G.Path, "Copias")), await engine.AddHelperAsync(disks.D.Path, disks.G.Path));
        Assert.Null(await engine.AddHelperAsync(disks.D.Path, disks.G.Path));    // ya ayuda
        Assert.Null(await engine.AddHelperAsync(disks.D.Path, disks.D.Path));    // es el mismo
        engine.ResumeAll();

        await AllCopiedAsync(disks, jobs, 6);
        Assert.True(disks.ReadsOf(disks.G) > 0, "el ayudante leyó algo");
        Assert.True(disks.ReadsOf(disks.D) > 0, "y el original también");
    }

    [Fact]
    public async Task A_helper_reads_only_what_it_has_equal()
    {
        using var disks = Copies(4, slowD: TimeSpan.FromMilliseconds(10));
        File.Delete(Path.Combine(disks.G.Path, "Copias/A/A1.bin"));
        Write(disks.G, "Copias/B/B2.bin", 7, size: 1_000);
        await using var engine = Engines.Create(disks.Setup);
        var (_, jobs) = await EachShowAsync(engine, disks, 4);
        Assert.Equal(10, (await engine.AddHelperAsync(disks.D.Path, Path.Combine(disks.G.Path, "Copias")))!.Value.Files);
        engine.ResumeAll();
        foreach (var job in jobs)
        {
            Assert.Equal(new Outcome(4, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        }

        foreach (var (show, i) in _shows.Select((s, i) => (s, i)))
        {
            Assertions.SameTree(Path.Combine(disks.D.Path, show), Path.Combine(disks.Targets[i].Path, show));
        }
    }

    // Mismo nombre y tamaño, pero otra fecha: no es el mismo. Y lo que se tira después también se lo reparten.
    [Fact]
    public async Task A_helper_needs_the_same_date_and_also_helps_with_what_comes_later()
    {
        using var disks = Copies(4, slowD: TimeSpan.FromMilliseconds(20));
        File.SetLastWriteTimeUtc(Path.Combine(disks.G.Path, "Copias/A/A0.bin"), _day.AddHours(1));
        await using var engine = Engines.Create(disks.Setup);
        var first = await engine.AddTargetAsync(disks.Targets[0].Path, _byReader);
        engine.Pause(first);
        var a = engine.Copy([Path.Combine(disks.D.Path, "A")], [first]);
        await QueuedAsync(engine, first, 4);
        Assert.Equal(3, (await engine.AddHelperAsync(disks.D.Path, disks.G.Path))!.Value.Files);

        // Ficheros que no estaban al añadirlo, en la misma carpeta de los dos discos.
        var later = new List<IJobUnderTest>();
        for (var t = 1; t <= 2; t++)
        {
            var files = new List<string>();
            for (var i = 0; i < 6; i++)
            {
                files.Add(Write(disks.D, $"A/n{t}{i}.bin", t * 10 + i));
                Write(disks.G, $"Copias/A/n{t}{i}.bin", t * 10 + i);
            }
            later.Add(engine.Copy(files, [await engine.AddTargetAsync(disks.Targets[t].Path, _byReader)]));
        }
        foreach (var job in later)
        {
            Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        }

        Assert.Contains(disks.Reads, p => p.StartsWith(Path.Combine(disks.G.Path, "Copias", "A", "n"), StringComparison.Ordinal));
        engine.Resume(first);
        Assert.Equal(new Outcome(4, 0, 0, 0), await a.Completion.WaitAsync(_timeout, Ct));
        Assert.DoesNotContain(disks.Reads, p => p == Path.Combine(disks.G.Path, "Copias", "A", "A0.bin"));
    }

    // Lo lea quien lo lea, en el destino queda la fecha del original.
    [Fact]
    public async Task What_a_helper_reads_keeps_the_date_of_the_original()
    {
        using var disks = Copies(4, slowD: TimeSpan.FromMilliseconds(30));
        foreach (var file in Directory.GetFiles(disks.G.Path, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, _day.AddSeconds(1));
        }

        await using var engine = Engines.Create(disks.Setup);
        var (_, jobs) = await EachShowAsync(engine, disks, 4);
        Assert.NotNull(await engine.AddHelperAsync(disks.D.Path, disks.G.Path));
        engine.ResumeAll();
        await AllCopiedAsync(disks, jobs, 4);
        Assert.True(disks.ReadsOf(disks.G) > 0);
        Assert.All(disks.Targets.SelectMany(t => Directory.GetFiles(t.Path, "*.bin", SearchOption.AllDirectories)), f => Assert.Equal(_day, File.GetLastWriteTimeUtc(f)));
    }

    // El que ayuda se desenchufa: lo suyo lo lee el original, sin gastar ni un intento, y deja de ayudar.
    [Fact]
    public async Task A_helper_that_goes_away_costs_nothing()
    {
        using var disks = Copies(12, slowD: TimeSpan.FromMilliseconds(10));
        await using var engine = Engines.Create(disks.Setup);
        var (_, jobs) = await EachShowAsync(engine, disks, 12, new CopySetup { Retries = 0 });
        Assert.Equal(36, (await engine.AddHelperAsync(disks.D.Path, disks.G.Path))!.Value.Files);
        Directory.Move(Path.Combine(disks.G.Path, "Copias"), Path.Combine(disks.G.Path, "Fuera"));
        engine.ResumeAll();
        foreach (var job in jobs)
        {
            Assert.Equal(new Outcome(12, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        }

        Assert.DoesNotContain(engine.Seen, e => e.Kind is "FileFailed" or "FileRetrying");
        Assert.Single(engine.Seen, e => e.Kind == "HelperStopped");
        foreach (var target in disks.Targets)
        {
            Assertions.NoPartials(target.Path);
        }
    }

    [Fact]
    public async Task The_photo_shows_what_each_source_disk_has_left()
    {
        using var disks = Copies(4, slowD: TimeSpan.FromMilliseconds(20));
        await using var engine = (EngineUnderTest)Engines.Create(disks.Setup);
        var (_, jobs) = await EachShowAsync(engine, disks, 4);
        engine.SetParallel(disks.D.Path, 2);
        await engine.AddHelperAsync(disks.D.Path, disks.G.Path);
        engine.PauseReader(disks.D.Path);

        var reader = Assert.Single((await engine.SnapshotAsync()).Readers);
        Assert.Equal((disks.D.Path, true, 2, 12, 2_400_000L), (reader.Volume, reader.IsPaused, reader.Parallel, reader.Files, reader.Bytes));
        Assert.Equal(new ReaderHelper(disks.G.Path, Path.Combine(disks.G.Path, "Copias")), Assert.Single(reader.Helpers));
        Assert.Empty(reader.Reading);

        engine.ResumeReader(disks.D.Path);
        engine.ResumeAll();
        await WaitUntilAsync(async () => (await engine.SnapshotAsync()).Readers.Single().Reading.Count > 1, "lee varios a la vez");
        await AllCopiedAsync(disks, jobs, 4);
        reader = Assert.Single((await engine.SnapshotAsync()).Readers);
        Assert.Equal((0, 0L), (reader.Files, reader.Bytes));
    }

    // ───────── cambiar de disco ─────────

    // El disco viejo ya se puede quitar. Se elige el disco entero: la carpeta se busca sola.
    [Theory, InlineData(false), InlineData(true)]
    public async Task What_is_left_is_read_from_the_new_disk(bool isolated)
    {
        using var disks = Copies(6);
        await using var engine = Engines.Create(disks.Setup);
        engine.PauseAll();
        List<TargetRef> targets = [];
        foreach (var dir in disks.Targets)
        {
            targets.Add(await engine.AddTargetAsync(dir.Path, new TargetSetup { Isolated = isolated }));
        }

        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], targets);
        foreach (var target in targets)
        {
            await QueuedAsync(engine, target, 6);
        }

        var done = await engine.SwitchAsync(disks.D.Path, disks.G.Path);
        Assert.True(done.Switched);
        Assert.Equal((Path.Combine(disks.D.Path, "A"), Path.Combine(disks.G.Path, "Copias", "A")), (done.From, done.To));
        Directory.Delete(Path.Combine(disks.D.Path, "A"), recursive: true);
        engine.ResumeAll();

        Assert.Equal(new Outcome(18, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        foreach (var dir in disks.Targets)
        {
            Assertions.SameTree(Path.Combine(disks.G.Path, "Copias", "A"), Path.Combine(dir.Path, "A"));
        }

        Assert.Equal(0, disks.ReadsOf(disks.D));
    }

    [Fact]
    public async Task Switching_while_copying_finishes_even_if_the_old_disk_goes()
    {
        using var disks = Copies(20, slowD: TimeSpan.FromMilliseconds(5));
        await using var engine = Engines.Create(disks.Setup);
        var target = await engine.AddTargetAsync(disks.Targets[0].Path);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target], new CopySetup { RetryDelays = [TimeSpan.FromMilliseconds(50)] });
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(target)).Count > 0, "uno copiado");

        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        Directory.Delete(Path.Combine(disks.D.Path, "A"), recursive: true);

        Assert.Equal(new Outcome(20, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(Path.Combine(disks.G.Path, "Copias", "A"), Path.Combine(disks.Targets[0].Path, "A"));
    }

    [Fact]
    public async Task Nothing_changes_if_something_is_missing()
    {
        using var disks = Copies(6);
        File.Delete(Path.Combine(disks.G.Path, "Copias/A/A5.bin"));
        Write(disks.G, "Copias/A/A2.bin", 1, size: 1_000);
        await using var engine = Engines.Create(disks.Setup);
        engine.PauseAll();
        var target = await engine.AddTargetAsync(disks.Targets[0].Path);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target]);
        await QueuedAsync(engine, target, 6);

        var done = await engine.SwitchAsync(disks.D.Path, Path.Combine(disks.G.Path, "Copias", "A"));
        Assert.False(done.Switched);
        Assert.Equal(["A2.bin", "A5.bin"], done.Missing.Order());
        Assert.False((await engine.SwitchAsync(disks.D.Path, disks.D.Path)).Switched);
        Assert.False((await engine.SwitchAsync(disks.D.Path, Path.Combine(disks.G.Path, "no"))).Switched);
        Assert.False((await engine.SwitchAsync(disks.G.Path, disks.D.Path)).Switched);       // de G no se lee nada
        engine.ResumeAll();
        Assert.Equal(new Outcome(6, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(0, disks.ReadsOf(disks.G));
    }

    [Fact]
    public async Task The_pause_follows_the_reader_to_its_new_disk()
    {
        using var disks = Copies(3);
        await using var engine = Engines.Create(disks.Setup);
        engine.PauseAll();
        var target = await engine.AddTargetAsync(disks.Targets[0].Path);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target]);
        await QueuedAsync(engine, target, 3);
        engine.PauseReader(disks.D.Path);
        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        engine.ResumeAll();
        await Task.Delay(200, Ct);
        Assert.Empty(disks.Reads);

        engine.ResumeReader(disks.G.Path);
        Assert.Equal(new Outcome(3, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
    }

    // El origen se cae a mitad y no vuelve: sus ficheros lo esperan, y al cambiarlo siguen al momento.
    [Fact]
    public async Task A_source_that_went_away_can_be_replaced_while_its_files_wait()
    {
        using var disks = Copies(4);
        var gone = 0;
        disks.OnRead = path =>
        {
            if (disks.VolumeOf(path) != disks.D.Path)
            {
                return;
            }

            Volatile.Write(ref gone, 1);
            throw new IOException("La red se cortó (simulado).", OperatingSystem.IsWindows() ? unchecked((int)0x80070040) : OperatingSystem.IsMacOS() ? 50 : 100);
        };
        await using var engine = Engines.Create(disks.Setup with
        {
            SourceProbeEvery = TimeSpan.FromMinutes(5),
            Unplugged = root => Volatile.Read(ref gone) == 1 && root == disks.D.Path,
        });
        var target = await engine.AddTargetAsync(disks.Targets[0].Path, _byReader);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target], new CopySetup { Retries = 0 });
        await WaitUntilAsync(() => Task.FromResult(engine.Seen.Any(e => e is { Kind: "SourceAvailability", Code: "Away" })), "sabe que se fue");

        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        Assert.Equal(new Outcome(4, 0, 0, 0), await job.Completion.WaitAsync(TimeSpan.FromSeconds(20), Ct));
        Assertions.SameTree(Path.Combine(disks.D.Path, "A"), Path.Combine(disks.Targets[0].Path, "A"));
    }

    // Se cambia mientras lee uno del de antes, y esa lectura falla: del nuevo aún no se ha intentado, y no gasta su intento.
    [Fact]
    public async Task What_the_old_disk_fails_to_read_after_the_switch_is_read_from_the_new_one()
    {
        using var disks = Copies(4);
        using var reading = new ManualResetEventSlim();
        using var switched = new ManualResetEventSlim();
        disks.OnRead = path =>
        {
            if (disks.VolumeOf(path) == disks.D.Path)
            {
                reading.Set();
                switched.Wait(_timeout, Ct);
                throw new IOException("El disco falló (simulado).");
            }
        };
        await using var engine = Engines.Create(disks.Setup);
        var target = await engine.AddTargetAsync(disks.Targets[0].Path, _byReader);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target], new CopySetup { Retries = 0 });
        await QueuedAsync(engine, target, 4);
        await WaitUntilAsync(() => Task.FromResult(reading.IsSet), "lee del de antes");

        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        switched.Set();
        Assert.Equal(new Outcome(4, 0, 0, 0), await job.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(Path.Combine(disks.G.Path, "Copias", "A"), Path.Combine(disks.Targets[0].Path, "A"));
    }

    // Lo que falló también cambia: al reintentarlo se busca en el nuevo.
    [Fact]
    public async Task What_failed_is_read_from_the_new_disk_when_retried()
    {
        using var disks = Copies(3);
        await using var engine = Engines.Create(disks.Setup);
        var target = await engine.AddTargetAsync(disks.Targets[0].Path);
        engine.Pause(target);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target], new CopySetup { Retries = 0 });
        await QueuedAsync(engine, target, 3);
        File.Delete(Path.Combine(disks.D.Path, "A/A1.bin"));
        engine.Resume(target);
        Assert.Equal(new Outcome(2, 0, 1, 0), await job.Completion.WaitAsync(_timeout, Ct));

        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        await engine.RetryFailedAsync(target);
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(target)).Count == 3, "llega el que falló");
        Assertions.SameTree(Path.Combine(disks.G.Path, "Copias", "A"), Path.Combine(disks.Targets[0].Path, "A"));
    }

    // Lo que no cupo, igual: cuando haya sitio se lee del nuevo.
    [Fact]
    public async Task What_did_not_fit_is_read_from_the_new_disk_when_there_is_room()
    {
        using var disks = Copies(3);
        long? free = 0;
        await using var engine = Engines.Create(disks.Setup with { FreeSpace = _ => free });
        var target = await engine.AddTargetAsync(disks.Targets[0].Path, new TargetSetup { ManualNoRoom = true });
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target]);
        Assert.Equal(new Outcome(0, 0, 0, 0, NoRoom: 3), await job.Completion.WaitAsync(_timeout, Ct));

        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        Directory.Delete(Path.Combine(disks.D.Path, "A"), recursive: true);
        free = 1_000_000_000;
        var again = await engine.RequeueNoRoomAsync(target);
        Assert.Equal(new Outcome(3, 0, 0, 0), await again!.Completion.WaitAsync(_timeout, Ct));
    }

    // Moviendo: el origen nuevo nadie pidió moverlo. No se borra ninguno de los dos.
    [Fact]
    public async Task Nothing_is_removed_from_either_disk_when_moving()
    {
        using var disks = Copies(4);
        await using var engine = Engines.Create(disks.Setup);
        engine.PauseAll();
        var target = await engine.AddTargetAsync(disks.Targets[0].Path);
        var job = engine.Copy([Path.Combine(disks.D.Path, "A")], [target], new CopySetup { Move = true });
        await QueuedAsync(engine, target, 4);
        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);
        engine.ResumeAll();

        Assert.Equal(new Outcome(4, 0, 0, 0, Kept: 4), await job.Completion.WaitAsync(_timeout, Ct));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(disks.D.Path, "A")).Length);
        Assert.Equal(4, Directory.GetFiles(Path.Combine(disks.G.Path, "Copias", "A")).Length);
        Assert.Equal(4, (await job.EventsAsync()).Count(e => e is { Kind: "SourceKept", Code: "SourceSwitched" }));
    }

    // Un origen que ya estaba en todos los suyos solo esperaba a que otra copia dejara de leerlo: ahora ya se quita.
    [Fact]
    public async Task A_moved_file_waiting_for_another_reader_is_removed_when_that_one_switches()
    {
        using var disks = Copies(1);
        await using var engine = Engines.Create(disks.Setup);
        var (a, b) = (await engine.AddTargetAsync(disks.Targets[0].Path), await engine.AddTargetAsync(disks.Targets[1].Path));
        engine.Pause(b);
        var copy = engine.Copy([Path.Combine(disks.D.Path, "A")], [b]);
        await QueuedAsync(engine, b, 1);
        var move = engine.Copy([Path.Combine(disks.D.Path, "A")], [a], new CopySetup { Move = true });
        await WaitUntilAsync(async () => (await engine.DeliveredAsync(a)).Count == 1, "copiado");
        Assert.True((await engine.SwitchAsync(disks.D.Path, disks.G.Path)).Switched);

        await WaitUntilAsync(() => Task.FromResult(!File.Exists(Path.Combine(disks.D.Path, "A/A0.bin"))), "se quita");
        engine.Resume(b);
        Assert.Equal(new Outcome(1, 0, 0, 0), await copy.Completion.WaitAsync(_timeout, Ct));
        Assert.True(File.Exists(Path.Combine(disks.G.Path, "Copias/A/A0.bin")));
        _ = await move.Completion.WaitAsync(_timeout, Ct);
    }
}
