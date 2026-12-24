namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Lo que la interfaz enseña de cada destino y de cada lector mientras se copia, y si algo del motor ha fallado.</summary>
public sealed class SnapshotDataTests
{
    private const int _chunk = 256 * 1024;
    private const int _size = 16 * _chunk;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class OneVolume(string root) : IVolumes { public string RootOf(string fullPath) => root; }

    private sealed class Io(int writeMs) : IIoThrottle
    {
        public volatile bool Odd;
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Odd ? throw new InvalidOperationException("raro") : Task.Delay(writeMs);
    }

    private static async Task<EngineSnapshot> UntilAsync(CopyEngine engine, Func<EngineSnapshot, bool> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (true)
        {
            var now = await engine.SnapshotAsync();
            if (condition(now))
            {
                return now;
            }

            Assert.True(DateTime.UtcNow < limit, "No llegó: " + what);
            await Task.Delay(5, Ct);
        }
    }

    // Lo de un aislado lo lee él: el lector del disco ni sale ni lo cuenta como suyo.
    [Fact]
    public async Task What_an_isolated_one_reads_is_not_of_the_reader()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        for (var i = 0; i < 3; i++)
        {
            src.File($"Show/{i}.mkv", _size, seed: i);
        }

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = _chunk }, new EngineServices { Throttle = new Io(40), Volumes = new OneVolume(src.Path) });
        var target = await engine.AddTargetAsync(a.Path, new TargetConfig { Read = ReadMode.Isolated, Isolated = new IsolatedRead(_chunk, 4 * _chunk) });
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [target]);
        var going = await UntilAsync(engine, s => s.Targets[0].Running.Count > 0, "copiando");
        Assert.Empty(going.Readers);
        engine.Reader(src.Path).Pause();
        var paused = await UntilAsync(engine, s => s.Readers.Count > 0, "su pausa sí se ve");
        Assert.Equal((true, 0), (paused.Readers[0].IsPaused, paused.Readers[0].Files));
        engine.Reader(src.Path).Resume();
        Assert.Equal(3, (await job.Completion).Completed);
    }

    [Fact]
    public async Task What_each_disk_and_reader_is_doing()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 4; i++)
        {
            src.File($"Show/{i}.mkv", _size, seed: i);
        }

        var io = new Io(60);
        await using var engine = CopyEngine.Create(new EngineOptions
        {
            SharedChunk = _chunk,
            Memory = new MemoryOptions { SharedRam = 6 * _chunk, ProcessRam = 2 * _chunk, ExtraRam = _chunk },
        }, new EngineServices { Throttle = io, Volumes = new OneVolume(src.Path) });
        var shared = await engine.AddTargetAsync(a.Path);
        var isolated = await engine.AddTargetAsync(b.Path, new TargetConfig { Read = ReadMode.Isolated, Isolated = new IsolatedRead(_chunk, 4 * _chunk) });
        shared.SetPriority(3);
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [shared, isolated]);

        var going = await UntilAsync(engine, s => s.Readers is [{ Total.Files: >= 1, Reading.Count: 1 }] && s.Targets.All(t => t.Ram.InUse > 0), "leyendo el segundo");
        var (one, two) = (going.Targets[0], going.Targets[1]);
        Assert.Equal((ReadMode.Shared, 3, 3L * _chunk), (one.Read, one.Priority, one.Ram.Limit));
        Assert.Equal((ReadMode.Isolated, 0, 4L * _chunk), (two.Read, two.Priority, two.Ram.Limit));
        Assert.InRange(one.Ram.InUse, 1, 6L * _chunk);
        var reader = going.Readers[0];
        var reading = reader.Reading[0];
        Assert.InRange(reading.Read, 0, _size);
        Assert.Equal(((long)_size, shared.Id), (reading.Length, Assert.Single(reading.Targets)));
        Assert.InRange(reader.Total.Bytes, _size, 4L * _size);
        Assert.Equal((4, 4L * _size), reader.Whole);   // el total de su barra no se mueve: cada fichero, una vez
        Assert.NotEqual(Guid.Empty, reader.Id);
        Assert.Equal(EngineHealth.Fine, going.Health);
        // Lee más deprisa de lo que se escribe: se ve que espera a los destinos, y su velocidad.
        await UntilAsync(engine, s => s.Readers is [{ State: ReaderState.WaitingWriters }], "espera a que escriban");

        shared.Pause(PauseAt.NextFile);
        var pausing = await UntilAsync(engine, s => s.Targets[0].PausesAtNextFile, "pausando");
        Assert.True(pausing.Targets[0].IsPausing);
        await UntilAsync(engine, s => s.Targets[0] is { IsPaused: true, IsPausing: false }, "ya en pausa");
        await UntilAsync(engine, s => s.Readers is [{ State: ReaderState.WaitingTargets, Reading.Count: 0 }], "nadie que lo reciba");
        engine.Reader(src.Path).Pause();
        await UntilAsync(engine, s => s.Readers is [{ State: ReaderState.Paused }], "lector en pausa");
        engine.Reader(src.Path).Resume();
        shared.Resume();

        await UntilAsync(engine, s => s.Readers is [{ Total.Speed: > 0 }], "su velocidad");
        await UntilAsync(engine, s => s.Readers is [{ State: ReaderState.Finished, Total: { Files: 4, Bytes: 4L * _size }, Whole: (4, 4L * _size) }], "ya leyó todo");
        await job.Completion.WaitAsync(_timeout, Ct);
        var end = await engine.SnapshotAsync();
        Assert.Empty(end.Readers);
        Assert.All(end.Targets, t => Assert.Equal(0, t.Ram.InUse));
    }

    // Un fallo que no es del disco: el fichero se reintenta y sigue, y queda a la vista que algo del motor falló.
    [Fact]
    public async Task What_fails_inside_does_not_go_unseen()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var io = new Io(1) { Odd = true };
        await using var engine = CopyEngine.Create(null, new EngineServices { Throttle = io });
        var job = engine.Copy([src.File("a.bin", 2_000_000)], [await engine.AddTargetAsync(dst.Path)], new CopyOptions { RetryDelays = [TimeSpan.FromMilliseconds(10)] });
        var seen = await UntilAsync(engine, s => s.Health.Faults > 0, "se ve");
        Assert.Equal("raro", seen.Health.Last);
        Assert.NotNull(seen.Health.At);
        io.Odd = false;
        await job.Completion.WaitAsync(_timeout, Ct);
    }
}
