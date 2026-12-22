namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// F2 — Poca RAM (plan §5, flujo 5): cuánta memoria ocupa lo leído y aún sin escribir según el modo, y
/// que al terminar vuelve a 0. Del motor viejo: <c>MemoryModeTests</c>, <c>BlockMemoryTests</c> y
/// <c>ThrottleTests</c>.
/// </summary>
public sealed class MemoryScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const int Chunk = 64 * 1024;
    private const long Cap = 4L * Chunk;
    private const int FileChunks = 32;

    /// <summary>Copia un fichero de 32 trozos a un disco lento y devuelve la RAM en uso más alta vista al escribir.</summary>
    private static async Task<long> WorstRamAsync(EngineFactory engines, MemorySetup memory, int slowMs)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("grande.bin", FileChunks * Chunk, seed: 1);
        long worst = 0;
        IEngineUnderTest? engine = null;
        var tap = new IoTap
        {
            BeforeWrite = async () =>
            {
                var now = engine!.RamInUse;
                long seen;
                while ((seen = Interlocked.Read(ref worst)) < now && Interlocked.CompareExchange(ref worst, now, seen) != seen) { }
                await Task.Delay(slowMs, Ct);
            },
        };

        await using (engine = engines.Create(new EngineSetup { SharedChunk = Chunk, Memory = memory, Tap = tap }))
        {
            var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
            var outcome = await engine.Copy([file], [target]).Completion.WaitAsync(Timeout, Ct);

            Assert.Equal(new Outcome(1, 0, 0, 0), outcome);
            Assertions.SameFile(file, Path.Combine(dst.Path, "grande.bin"));
            Assert.Equal(0, engine.RamInUse);
        }
        return worst;
    }

    // MemoryModeTests.Bounded_stops_the_reader_at_the_slow_targets_ram
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Bounded_stops_the_reader_at_the_slow_disks_ram(EngineFactory engines)
    {
        // Sin RAM libre (sonda a 0) el fichero no cabe entero: el carril se acota a su RAM.
        var worst = await WorstRamAsync(engines, new MemorySetup { SharedRam = 8L * Chunk, ProcessRam = Cap, ExtraRam = 0, KeepFreeRam = 0, FreeRam = 0 }, slowMs: 5);

        // Su RAM, más el trozo que se escribe y el que el lector tiene en la mano.
        Assert.InRange(worst, 0, Cap + 2 * Chunk);
    }

    // MemoryModeTests.Throughput_lets_the_reader_run_past_the_targets_ram
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Throughput_lets_the_reader_run_past_the_disks_ram(EngineFactory engines)
    {
        var worst = await WorstRamAsync(engines, new MemorySetup { Throughput = true, SharedRam = 8L * Chunk, ProcessRam = Cap, ExtraRam = 0, KeepFreeRam = 0 }, slowMs: 20);

        Assert.True(worst > Cap, $"con rendimiento el lector se adelanta más de {Cap} bytes: {worst}");
        Assert.InRange(worst, 0, 8L * Chunk);   // pero nunca pasa del techo
    }

    // Lo que hace «limitar la RAM»: aunque el fichero quepa en la libre, el disco no pasa de su RAM.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Limiting_ram_bounds_the_disk_even_when_the_file_fits(EngineFactory engines)
    {
        var free = 64L * 1024 * 1024 * 1024;
        var bounded = await WorstRamAsync(engines, new MemorySetup { SharedRam = 64L * Chunk, ProcessRam = Cap, ExtraRam = 0, KeepFreeRam = 0, FreeRam = free }, slowMs: 5);
        var limited = await WorstRamAsync(engines, new MemorySetup { SharedRam = 64L * Chunk, ProcessRam = Cap, ExtraRam = 0, KeepFreeRam = 0, FreeRam = free, LimitRam = true }, slowMs: 5);

        Assert.True(bounded > Cap, $"sin limitar, el fichero que cabe va entero al carril: {bounded}");
        Assert.InRange(limited, 0, Cap + 2 * Chunk);
    }

    // ThrottleTests.The_throttle_sees_reads_and_writes
    [Theory]
    [MemberData(nameof(ThrottleCases))]
    public async Task The_io_tap_sees_reads_and_writes(EngineFactory engines, bool smallShared, int size)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/a.bin", size, seed: 1);
        var tap = new IoTap();

        await using var engine = engines.Create(new EngineSetup { Tap = tap });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = smallShared });
        var outcome = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(1, 0, 0, 0), outcome);
        Assert.True(tap.Reads > 0 && tap.Writes > 0, $"lecturas {tap.Reads}, escrituras {tap.Writes}");
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
    }

    public static TheoryData<EngineFactory, bool, int> ThrottleCases()
    {
        var data = new TheoryData<EngineFactory, bool, int>();
        foreach (var engines in Engines.Factories)
        {
            data.Add(engines, false, 10_000);
            data.Add(engines, true, 10_000);
            data.Add(engines, false, 3_000_000);
        }
        return data;
    }

    // BlockMemoryTests.A_native_copy_to_shared_and_isolated_targets_is_identical_and_frees_everything
    [Theory]
    [MemberData(nameof(NativeCases))]
    public async Task A_native_copy_is_identical_and_frees_everything(EngineFactory engines, bool throughput)
    {
        using var src = new TempDir("src");
        using var shared = new TempDir("shared");
        using var isolated = new TempDir("isolated");
        for (var i = 0; i < 6; i++) src.File($"Show/ep{i}.bin", 3 * Chunk + i * 1000, seed: i);
        src.File("Show/tiny.txt", 100, seed: 9);
        var show = Path.Combine(src.Path, "Show");

        var engine = engines.Create(new EngineSetup
        {
            SharedChunk = Chunk,
            Memory = new MemorySetup { Native = true, Throughput = throughput, SharedRam = 16L * Chunk },
        });
        await using (engine)
        {
            var targets = new[]
            {
                await engine.AddTargetAsync(shared.Path, new TargetSetup { SmallFilesShared = true }),
                await engine.AddTargetAsync(isolated.Path, new TargetSetup { Isolated = true }),
            };
            var outcome = await engine.Copy([show], targets).Completion.WaitAsync(Timeout, Ct);

            Assert.Equal(new Outcome(14, 0, 0, 0), outcome);
            foreach (var dir in new[] { shared, isolated })
            {
                Assertions.SameTree(show, Path.Combine(dir.Path, "Show"));
                Assertions.NoPartials(dir.Path);
            }
            Assert.Equal(0, engine.RamInUse);
        }
        Assert.Equal(0, engine.NativeLiveBytes);   // cerrar libera todo
    }

    public static TheoryData<EngineFactory, bool> NewOnlyModes()
    {
        var engines = Engines.Factories.Single(f => f.Name == "new");
        return new TheoryData<EngineFactory, bool> { { engines, false }, { engines, true } };
    }

    public static TheoryData<EngineFactory, bool> NativeCases()
    {
        var data = new TheoryData<EngineFactory, bool>();
        foreach (var engines in Engines.Factories)
        {
            data.Add(engines, false);
            data.Add(engines, true);
        }
        return data;
    }

    // La reserva de RAM libre: con menos libre que la reserva, el lector va de trozo en trozo, pero acaba.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Without_free_ram_the_reader_goes_one_chunk_at_a_time_and_finishes(EngineFactory engines)
    {
        var worst = await WorstRamAsync(engines, new MemorySetup { SharedRam = 16L * Chunk, KeepFreeRam = 1024L * 1024 * 1024, FreeRam = 0, LimitRam = true }, slowMs: 1);

        Assert.InRange(worst, 0, 2L * Chunk);
    }

    // Mientras le quepa en su RAM, un disco recibe un fichero tras otro aunque siga escribiendo el primero.
    [Theory]
    [InlineData("old", false)]
    [InlineData("old", true)]
    [InlineData("new", false)]
    [InlineData("new", true)]
    public async Task A_disk_receives_file_after_file_while_it_has_ram(string name, bool limitRam)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        const int Each = 5;
        for (var i = 0; i < 10; i++) src.File($"Show/{i}.bin", (long)Each * Chunk, seed: i);
        var read = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        var (writes, readByFirst) = (0, 0);
        var tap = new IoTap
        {
            BeforeReadOf = path => Task.FromResult(read[path] = true),
            BeforeWrite = async () =>
            {
                if (Interlocked.Increment(ref writes) == Each) readByFirst = read.Count;   // acaba el primero
                await Task.Delay(20, Ct);
            },
        };
        await using var engine = Engines.Factories.Single(f => f.Name == name).Create(new EngineSetup
        {
            SharedChunk = Chunk, Tap = tap,
            Memory = new MemorySetup { ProcessRam = 100L * Chunk, ExtraRam = 0, KeepFreeRam = 0, FreeRam = 0, LimitRam = limitRam },
        });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct);
        Assert.True(readByFirst >= 5, $"al acabar de escribir el primero solo había recibido {readByFirst}");
    }

    // «Limitar RAM»: el tope es del disco, sumando lo que le queda de un fichero y lo que llega del siguiente.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task Limited_ram_is_the_limit_of_all_the_files_of_a_disk_together(EngineFactory engines)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 6; i++) src.File($"Show/{i}.bin", 7L * Chunk, seed: i);
        long worst = 0;
        IEngineUnderTest? engine = null;
        var tap = new IoTap
        {
            BeforeWrite = async () =>
            {
                InterlockedMax(ref worst, engine!.RamInUse);
                await Task.Delay(5, Ct);
                InterlockedMax(ref worst, engine.RamInUse);
            },
        };
        await using (engine = engines.Create(new EngineSetup
        {
            SharedChunk = Chunk, Tap = tap,
            Memory = new MemorySetup { ProcessRam = 8L * Chunk, ExtraRam = 2L * Chunk, KeepFreeRam = 0, LimitRam = true },
        }))
        {
            var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
            Assert.Equal(new Outcome(6, 0, 0, 0), await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(Timeout, Ct));
        }
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
        Assert.InRange(worst, 6L * Chunk, 10L * Chunk);
    }

    private static void InterlockedMax(ref long max, long value)
    {
        long seen;
        while ((seen = Interlocked.Read(ref max)) < value && Interlocked.CompareExchange(ref max, value, seen) != seen) { }
    }

    // Con poca RAM libre en el equipo no se duerme: el viejo espera 100 ms en cada trozo y tarda veinte veces más.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Little_free_ram_does_not_put_the_reader_to_sleep(bool limitRam)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 100L * Chunk);
        await using var engine = Engines.Factories.Single(f => f.Name == "new").Create(new EngineSetup
        {
            SharedChunk = Chunk,
            Memory = new MemorySetup { KeepFreeRam = 1024L * 1024 * 1024, FreeRam = 0, LimitRam = limitRam },
        });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(new Outcome(1, 0, 0, 0), await engine.Copy([file], [target]).Completion.WaitAsync(Timeout, Ct));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {watch.Elapsed.TotalSeconds:F1} s");   // durmiéndose serían 10
    }

    // Dos volúmenes de origen, tres discos y un techo de RAM de pocos trozos: nadie se queda esperando a
    // nadie y todo llega entero. Cada lectura reserva su RAM antes de empezar, y no empieza si no cabe
    // (ReadRamRules); luego solo espera a sus propios carriles.
    // Solo el motor nuevo: el viejo se cuelga siempre aquí, en los dos modos (21-12-2026). Un lector
    // llena el techo con trozos para un disco que aún escribe lo del otro volumen, y el otro lector ya no
    // consigue RAM para acabarlo. Ver docs/refactor-engine-copy/oraculo.md, «Diferencias conocidas».
    [Theory]
    [MemberData(nameof(NewOnlyModes))]
    public async Task Two_source_volumes_with_a_tiny_ram_ceiling_never_hang(EngineFactory engines, bool throughput)
    {
        using var v1 = new TempDir("v1");
        using var v2 = new TempDir("v2");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        for (var i = 0; i < 5; i++)
        {
            v1.File($"One/{i}.bin", 5 * Chunk + i * 333, seed: i);
            v2.File($"Two/{i}.bin", 7 * Chunk + i * 777, seed: 50 + i);
        }
        var one = Path.Combine(v1.Path, "One");
        var two = Path.Combine(v2.Path, "Two");
        string VolumeOf(string path) => path.StartsWith(v1.Path, StringComparison.Ordinal) ? v1.Path : v2.Path;
        var slow = new IoTap { BeforeWrite = () => Task.Delay(1, Ct) };

        await using var engine = engines.Create(new EngineSetup
        {
            SharedChunk = Chunk,
            VolumeOf = VolumeOf,
            Tap = slow,
            Memory = new MemorySetup { Throughput = throughput, SharedRam = 3L * Chunk, ProcessRam = 2L * Chunk, ExtraRam = 0, KeepFreeRam = 0 },
        });
        var targets = new[]
        {
            await engine.AddTargetAsync(a.Path, new TargetSetup { SmallFilesShared = true }),
            await engine.AddTargetAsync(b.Path, new TargetSetup { SmallFilesShared = true }),
            await engine.AddTargetAsync(c.Path, new TargetSetup { SmallFilesShared = true }),
        };
        var first = engine.Copy([one], targets);
        var second = engine.Copy([two], [targets[0], targets[2]]);
        var outcomes = await Task.WhenAll(first.Completion, second.Completion).WaitAsync(Timeout, Ct);

        Assert.Equal(new Outcome(15, 0, 0, 0), outcomes[0]);
        Assert.Equal(new Outcome(10, 0, 0, 0), outcomes[1]);
        foreach (var dst in new[] { a, b, c })
        {
            Assertions.SameTree(one, Path.Combine(dst.Path, "One"));
            Assertions.NoPartials(dst.Path);
        }
        Assertions.SameTree(two, Path.Combine(a.Path, "Two"));
        Assertions.SameTree(two, Path.Combine(c.Path, "Two"));
        Assert.Equal(0, engine.RamInUse);
    }
}
