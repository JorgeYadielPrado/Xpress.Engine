namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>Poca RAM: cuánta memoria ocupa lo leído y aún sin escribir según el modo, y que al terminar vuelve a 0.</summary>
public sealed class MemoryScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(90);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const int _chunk = 64 * 1024;
    private const long _cap = 4L * _chunk;
    private const int _fileChunks = 32;

    /// <summary>Copia un fichero de 32 trozos a un disco lento y devuelve la RAM en uso más alta vista al escribir.</summary>
    private static async Task<long> WorstRamAsync(MemorySetup memory, int slowMs)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("grande.bin", _fileChunks * _chunk, seed: 1);
        long worst = 0;
        IEngineUnderTest? engine = null;
        var tap = new IoTap
        {
            BeforeWrite = async () =>
            {
                var now = engine!.RamInUse;
                long seen;
                while ((seen = Interlocked.Read(ref worst)) < now && Interlocked.CompareExchange(ref worst, now, seen) != seen)
                { }
                await Task.Delay(slowMs, Ct);
            },
        };

        await using (engine = Engines.Create(new EngineSetup { SharedChunk = _chunk, Memory = memory, Tap = tap }))
        {
            var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
            var outcome = await engine.Copy([file], [target]).Completion.WaitAsync(_timeout, Ct);

            Assert.Equal(new Outcome(1, 0, 0, 0), outcome);
            Assertions.SameFile(file, Path.Combine(dst.Path, "grande.bin"));
            Assert.Equal(0, engine.RamInUse);
        }
        return worst;
    }

    [Fact]
    public async Task Bounded_stops_the_reader_at_the_slow_disks_ram()
    {
        // Sin RAM libre (sonda a 0) el fichero no cabe entero: el carril se acota a su RAM.
        var worst = await WorstRamAsync(new MemorySetup { SharedRam = 8L * _chunk, ProcessRam = _cap, ExtraRam = 0, KeepFreeRam = 0, FreeRam = 0 }, slowMs: 5);

        // Su RAM, más el trozo que se escribe y el que el lector tiene en la mano.
        Assert.InRange(worst, 0, _cap + 2 * _chunk);
    }

    [Fact]
    public async Task Throughput_lets_the_reader_run_past_the_disks_ram()
    {
        var worst = await WorstRamAsync(new MemorySetup { Throughput = true, SharedRam = 8L * _chunk, ProcessRam = _cap, ExtraRam = 0, KeepFreeRam = 0 }, slowMs: 20);

        Assert.True(worst > _cap, $"con rendimiento el lector se adelanta más de {_cap} bytes: {worst}");
        Assert.InRange(worst, 0, 8L * _chunk);   // pero nunca pasa del techo
    }

    // Lo que hace «limitar la RAM»: aunque el fichero quepa en la libre, el disco no pasa de su RAM.
    [Fact]
    public async Task Limiting_ram_bounds_the_disk_even_when_the_file_fits()
    {
        var free = 64L * 1024 * 1024 * 1024;
        var bounded = await WorstRamAsync(new MemorySetup { SharedRam = 64L * _chunk, ProcessRam = _cap, ExtraRam = 0, KeepFreeRam = 0, FreeRam = free }, slowMs: 5);
        var limited = await WorstRamAsync(new MemorySetup { SharedRam = 64L * _chunk, ProcessRam = _cap, ExtraRam = 0, KeepFreeRam = 0, FreeRam = free, LimitRam = true }, slowMs: 5);

        Assert.True(bounded > _cap, $"sin limitar, el fichero que cabe va entero al carril: {bounded}");
        Assert.InRange(limited, 0, _cap + 2 * _chunk);
    }

    [Theory]
    [InlineData(false, 10_000)]
    [InlineData(true, 10_000)]
    [InlineData(false, 3_000_000)]
    public async Task The_io_tap_sees_reads_and_writes(bool smallShared, int size)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        src.File("Show/a.bin", size, seed: 1);
        var tap = new IoTap();

        await using var engine = Engines.Create(new EngineSetup { Tap = tap });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = smallShared });
        var outcome = await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);

        Assert.Equal(new Outcome(1, 0, 0, 0), outcome);
        Assert.True(tap.Reads > 0 && tap.Writes > 0, $"lecturas {tap.Reads}, escrituras {tap.Writes}");
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task A_native_copy_is_identical_and_frees_everything(bool throughput)
    {
        using var src = new TempDir("src");
        using var shared = new TempDir("shared");
        using var isolated = new TempDir("isolated");
        for (var i = 0; i < 6; i++)
        {
            src.File($"Show/ep{i}.bin", 3 * _chunk + i * 1000, seed: i);
        }

        src.File("Show/tiny.txt", 100, seed: 9);
        var show = Path.Combine(src.Path, "Show");

        var engine = Engines.Create(new EngineSetup
        {
            SharedChunk = _chunk,
            Memory = new MemorySetup { Native = true, Throughput = throughput, SharedRam = 16L * _chunk },
        });
        await using (engine)
        {
            var targets = new[]
            {
                await engine.AddTargetAsync(shared.Path, new TargetSetup { SmallFilesShared = true }),
                await engine.AddTargetAsync(isolated.Path, new TargetSetup { Isolated = true }),
            };
            var outcome = await engine.Copy([show], targets).Completion.WaitAsync(_timeout, Ct);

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

    // La reserva de RAM libre: con menos libre que la reserva, el lector va de trozo en trozo, pero acaba.
    [Fact]
    public async Task Without_free_ram_the_reader_goes_one_chunk_at_a_time_and_finishes()
    {
        var worst = await WorstRamAsync(new MemorySetup { SharedRam = 16L * _chunk, KeepFreeRam = 1024L * 1024 * 1024, FreeRam = 0, LimitRam = true }, slowMs: 1);

        Assert.InRange(worst, 0, 2L * _chunk);
    }

    // Mientras le quepa en su RAM, un disco recibe un fichero tras otro aunque siga escribiendo el primero.
    [Theory, InlineData(false), InlineData(true)]
    public async Task A_disk_receives_file_after_file_while_it_has_ram(bool limitRam)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        const int Each = 5;
        for (var i = 0; i < 10; i++)
        {
            src.File($"Show/{i}.bin", (long)Each * _chunk, seed: i);
        }

        var read = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>();
        var (writes, readByFirst) = (0, 0);
        var tap = new IoTap
        {
            BeforeReadOf = path => Task.FromResult(read[path] = true),
            BeforeWrite = async () =>
            {
                if (Interlocked.Increment(ref writes) == Each)
                {
                    readByFirst = read.Count;   // acaba el primero
                }

                await Task.Delay(20, Ct);
            },
        };
        await using var engine = Engines.Create(new EngineSetup
        {
            SharedChunk = _chunk,
            Tap = tap,
            Memory = new MemorySetup { ProcessRam = 100L * _chunk, ExtraRam = 0, KeepFreeRam = 0, FreeRam = 0, LimitRam = limitRam },
        });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
        await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);
        Assert.True(readByFirst >= 5, $"al acabar de escribir el primero solo había recibido {readByFirst}");
    }

    // «Limitar RAM»: el tope es del disco, sumando lo que le queda de un fichero y lo que llega del siguiente.
    [Fact]
    public async Task Limited_ram_is_the_limit_of_all_the_files_of_a_disk_together()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 6; i++)
        {
            src.File($"Show/{i}.bin", 7L * _chunk, seed: i);
        }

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
        await using (engine = Engines.Create(new EngineSetup
        {
            SharedChunk = _chunk,
            Tap = tap,
            Memory = new MemorySetup { ProcessRam = 8L * _chunk, ExtraRam = 2L * _chunk, KeepFreeRam = 0, LimitRam = true },
        }))
        {
            var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
            Assert.Equal(new Outcome(6, 0, 0, 0), await engine.Copy([Path.Combine(src.Path, "Show")], [target]).Completion.WaitAsync(_timeout, Ct));
        }
        Assertions.SameTree(Path.Combine(src.Path, "Show"), Path.Combine(dst.Path, "Show"));
        Assert.InRange(worst, 6L * _chunk, 10L * _chunk);
    }

    private static void InterlockedMax(ref long max, long value)
    {
        long seen;
        while ((seen = Interlocked.Read(ref max)) < value && Interlocked.CompareExchange(ref max, value, seen) != seen)
        { }
    }

    // Con poca RAM libre en el equipo no se duerme en cada trozo: tardaría veinte veces más.
    [Theory, Trait("Category", "Speed")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Little_free_ram_does_not_put_the_reader_to_sleep(bool limitRam)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 100L * _chunk);
        await using var engine = Engines.Create(new EngineSetup
        {
            SharedChunk = _chunk,
            Memory = new MemorySetup { KeepFreeRam = 1024L * 1024 * 1024, FreeRam = 0, LimitRam = limitRam },
        });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { SmallFilesShared = true });
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(new Outcome(1, 0, 0, 0), await engine.Copy([file], [target]).Completion.WaitAsync(_timeout, Ct));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {watch.Elapsed.TotalSeconds:F1} s");   // durmiéndose serían 10
    }

    // Dos volúmenes de origen, tres discos y un techo de RAM de pocos trozos: nadie se queda esperando a
    // nadie y todo llega entero. Cada lectura reserva su RAM antes de empezar, y no empieza si no cabe
    // (ReadRamRules); luego solo espera a sus propios carriles.
    // Si no, un lector llena el techo con trozos para un disco que aún escribe lo del otro volumen, y el otro lector ya no
    // consigue RAM para acabarlo.
    [Theory, InlineData(false), InlineData(true)]
    public async Task Two_source_volumes_with_a_tiny_ram_ceiling_never_hang(bool throughput)
    {
        using var v1 = new TempDir("v1");
        using var v2 = new TempDir("v2");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        for (var i = 0; i < 5; i++)
        {
            v1.File($"One/{i}.bin", 5 * _chunk + i * 333, seed: i);
            v2.File($"Two/{i}.bin", 7 * _chunk + i * 777, seed: 50 + i);
        }
        var one = Path.Combine(v1.Path, "One");
        var two = Path.Combine(v2.Path, "Two");
        string VolumeOf(string path) => path.StartsWith(v1.Path, StringComparison.Ordinal) ? v1.Path : v2.Path;
        var slow = new IoTap { BeforeWrite = () => Task.Delay(1, Ct) };

        await using var engine = Engines.Create(new EngineSetup
        {
            SharedChunk = _chunk,
            VolumeOf = VolumeOf,
            Tap = slow,
            Memory = new MemorySetup { Throughput = throughput, SharedRam = 3L * _chunk, ProcessRam = 2L * _chunk, ExtraRam = 0, KeepFreeRam = 0 },
        });
        var targets = new[]
        {
            await engine.AddTargetAsync(a.Path, new TargetSetup { SmallFilesShared = true }),
            await engine.AddTargetAsync(b.Path, new TargetSetup { SmallFilesShared = true }),
            await engine.AddTargetAsync(c.Path, new TargetSetup { SmallFilesShared = true }),
        };
        var first = engine.Copy([one], targets);
        var second = engine.Copy([two], [targets[0], targets[2]]);
        var outcomes = await Task.WhenAll(first.Completion, second.Completion).WaitAsync(_timeout, Ct);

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
