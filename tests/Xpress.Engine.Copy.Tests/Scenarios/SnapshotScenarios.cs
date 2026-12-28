namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Ver cómo va: la foto del motor. Con trabajo por hacer nunca parece terminado, y los números dicen lo que hay en el dispositivo.
/// </summary>
public sealed class SnapshotScenarios
{
    private const int _mb = 1024 * 1024;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No se cumplió: {what}");
            await Task.Delay(10, Ct);
        }
    }

    private static string Show(TempDir src, int files, int size = _mb)
    {
        for (var i = 0; i < files; i++)
        {
            src.File($"Show/e{i}.bin", size, seed: i);
        }

        return Path.Combine(src.Path, "Show");
    }

    /// <summary>Mira la foto sin parar y apunta cualquier momento en que mienta.</summary>
    private sealed class Watcher : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        public List<string> Problems { get; } = [];

        public Watcher(IEngineUnderTest engine, TargetRef target) => _loop = Task.Run(async () =>
        {
            while (!_stop.IsCancellationRequested)
            {
                var t = await engine.ShowAsync(target);
                var open = t.FilesDone < t.FilesTotal || t.FilesReplacing > 0 || t.Running.Count > 0;
                var closing = t.Running.Any(r => r.Written == r.Length);       // escrito entero y aún asegurándose
                if (t.BytesDone > t.BytesTotal || t.FilesDone > t.FilesTotal)
                {
                    Add("entregado por encima del total", t);
                }

                if (t.ProgressDone > t.ProgressTotal)
                {
                    Add("avance por encima del total", t);
                }

                if (open && t.Percent >= 100)
                {
                    Add("100 % con trabajo", t);
                }

                if (open && !closing && t.ProgressTotal > 0 && t.ProgressDone >= t.ProgressTotal)
                {
                    Add("parece terminado con trabajo", t);
                }

                if (t.Running.Any(r => r.Written > r.Length))
                {
                    Add("un fichero por encima de su tamaño", t);
                }

                if (t.BytesRemaining < 0 || t.ProgressDone < 0)
                {
                    Add("negativo", t);
                }

                await Task.Delay(3);
            }
        });

        private void Add(string problem, Shown t)
        {
            if (Problems.Count < 10)
            {
                Problems.Add($"{problem}: {t} [{string.Join(' ', t.Running)}]");
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _loop;
        }
    }

    private static void Finished(Shown t, int files, long bytes)
    {
        Assert.Equal((files, bytes, files, bytes), (t.FilesDone, t.BytesDone, t.FilesTotal, t.BytesTotal));
        Assert.Equal((0, 0, 0L, t.ProgressTotal, 100.0), (t.FilesReplacing, t.Running.Count, t.BytesRemaining, t.ProgressDone, t.Percent));
    }

    // Falla a mitad de dos ficheros, se reintentan a mano, se borra todo y se vuelve a tirar.
    [Theory, InlineData(false), InlineData(true)]
    public async Task It_never_looks_finished_while_there_is_work(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var show = Show(src, files: 5);
        var writes = 0;
        var failing = true;
        await using var engine = Engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            DeviceProbeWindow = TimeSpan.FromMilliseconds(50),
            Tap = new IoTap
            {
                BeforeWrite = async () =>
                {
                    await Task.Delay(2);
                    if (Volatile.Read(ref failing) && Interlocked.Increment(ref writes) is 2 or 4)
                    {
                        throw new IOException("Error de E/S.");
                    }
                },
            },
        });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated, SmallFilesShared = true });
        await using var watcher = new Watcher(engine, target);

        var first = await engine.Copy([show], [target], new CopySetup { Retries = 0 }).Completion.WaitAsync(_timeout, Ct);
        Assert.Equal(2, first.Failed);
        Assert.Equal((3, 2), (await engine.ShowAsync(target)) is var s ? (s.FilesDone, s.FilesFailed) : default);
        Volatile.Write(ref failing, false);
        await engine.RetryFailedAsync(target);
        await WaitUntilAsync(async () => await engine.ShowAsync(target) is { FilesDone: 5, FilesFailed: 0, Running.Count: 0 }, "se copian los fallidos");
        Finished(await engine.ShowAsync(target), 5, 5 * _mb);

        Directory.Delete(Path.Combine(dst.Path, "Show"), recursive: true);
        Assert.Equal(5, (await engine.Copy([show], [target]).Completion.WaitAsync(_timeout, Ct)).Completed);
        var end = await engine.ShowAsync(target);
        Finished(end, 5, 5 * _mb);
        Assert.Equal(5, end.Recopied);
        Assert.Empty(watcher.Problems);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task Unplugging_in_the_middle_keeps_the_numbers_right(bool isolated)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var writes = 0;
        var away = 0;
        await using var engine = Engines.Create(new EngineSetup
        {
            SharedChunk = 64 * 1024,
            DeviceProbeWindow = TimeSpan.FromMilliseconds(50),
            Unplugged = _ => Volatile.Read(ref away) == 1,
            Tap = new IoTap
            {
                BeforeWrite = async () =>
                {
                    await Task.Delay(3);
                    if (Interlocked.Increment(ref writes) == 4)
                    {
                        Volatile.Write(ref away, 1);
                    }

                    if (Volatile.Read(ref away) == 1)
                    {
                        throw new IOException("El dispositivo no está listo.");
                    }
                },
            },
        });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated, SmallFilesShared = true });
        await using var watcher = new Watcher(engine, target);
        var job = engine.Copy([Show(src, files: 6)], [target]);
        await WaitUntilAsync(async () => !(await engine.ShowAsync(target)).Connected, "desconectado");
        await Task.Delay(200, Ct);
        Volatile.Write(ref away, 0);
        Assert.Equal(6, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Finished(await engine.ShowAsync(target), 6, 6 * _mb);
        Assert.Empty(watcher.Problems);
    }

    // Lo que se cancela no está copiado: no se ve un 100 %. Con algo nuevo que hacer, deja de pesar.
    [Fact]
    public async Task Cancelling_does_not_look_like_everything_was_copied()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var files = Enumerable.Range(0, 5).Select(i => src.File($"f{i}.bin", _mb, seed: i)).ToList();
        await using var engine = Engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy(files[..2], [target]).Completion.WaitAsync(_timeout, Ct);
        engine.Pause(target);
        var job = engine.Copy(files[2..4], [target]);
        await WaitUntilAsync(async () => await engine.ShowAsync(target) is { FilesTotal: 4, Paused: true }, "en cola");
        engine.Cancel(target);
        await job.Completion.WaitAsync(_timeout, Ct);
        var cancelled = await engine.ShowAsync(target);
        Assert.Equal((50.0, 2, 2, 2), (cancelled.Percent, cancelled.Cancelled, cancelled.FilesDone, cancelled.FilesTotal));

        engine.Resume(target);
        await engine.Copy(files[4..], [target]).Completion.WaitAsync(_timeout, Ct);
        var after = await engine.ShowAsync(target);
        Finished(after, 3, 3 * _mb);
        Assert.Equal(2, after.Cancelled);
    }

    // Cambia el origen: se reemplaza, cuenta una vez y con el tamaño de ahora.
    [Fact]
    public async Task Replacing_a_file_counts_it_once()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 500_000, seed: 1);
        await using var engine = Engines.Create(new EngineSetup());
        var target = await engine.AddTargetAsync(dst.Path);
        await engine.Copy([file], [target]).Completion.WaitAsync(_timeout, Ct);
        File.SetLastWriteTimeUtc(src.File("a.bin", 600_000, seed: 9), DateTime.UtcNow.AddMinutes(5));
        engine.Pause(target);
        var job = engine.Copy([file], [target]);
        await WaitUntilAsync(async () => (await engine.ShowAsync(target)).FilesReplacing == 1, "en cola");
        var waiting = await engine.ShowAsync(target);
        Assert.Equal((1, 1, 0L, 600_000L, 0.0), (waiting.FilesDone, waiting.FilesTotal, waiting.ProgressDone, waiting.BytesRemaining, waiting.Percent));
        engine.Resume(target);
        await job.Completion.WaitAsync(_timeout, Ct);
        var end = await engine.ShowAsync(target);
        Finished(end, 1, 600_000);
        Assert.Equal(1, end.Recopied);
    }

    // El libre de ahora y el que quedará; lo que no cabe no cuenta como por copiar.
    [Fact]
    public async Task The_free_space_and_what_does_not_fit()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = Engines.Create(new EngineSetup { FreeSpace = _ => 2_500_000, FreeSpaceInterval = TimeSpan.FromMinutes(5) });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { ManualNoRoom = true });
        engine.SetAlias(target, "ana");
        engine.Pause(target);
        engine.Copy([Show(src, files: 4, size: 1_000_000)], [target]);
        await WaitUntilAsync(async () => await engine.ShowAsync(target) is { NoRoomFiles: 2, FilesTotal: 2, Free: not null }, "planificado");
        var t = await engine.ShowAsync(target);
        Assert.Equal((2_500_000L, 500_000L, 2_000_000L, "ANA"), (t.Free, t.FreeAfter, t.BytesRemaining, t.Alias));
    }

    // Lo que escribe ya estaba descontado: el libre al terminar no sube mientras escribe ni baja al acabar cada fichero.
    [Fact]
    public async Task The_free_space_at_the_end_does_not_move_while_it_copies()
    {
        const int Chunk = 64 * 1024;
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = Engines.Create(new EngineSetup
        {
            FreeSpace = _ => 20 * _mb,
            FreeSpaceInterval = TimeSpan.FromMinutes(5),
            SharedChunk = Chunk,
            Tap = new IoTap { BeforeWrite = () => Task.Delay(10, Ct) },
        });
        var target = await engine.AddTargetAsync(dst.Path);
        await WaitUntilAsync(async () => (await engine.ShowAsync(target)).Free is not null, "el libre se sabe desde el alta");
        engine.Pause(target);
        var job = engine.Copy([Show(src, files: 4, size: 2 * _mb)], [target]);
        await WaitUntilAsync(async () => await engine.ShowAsync(target) is { FilesTotal: 4 }, "planificado");
        engine.Resume(target);
        List<(long Free, long After, long Left)> seen = [];
        while (!job.Completion.IsCompleted)
        {
            var t = await engine.ShowAsync(target);
            if (t.BytesRemaining > 0)
            {
                seen.Add((t.Free!.Value, t.FreeAfter!.Value, t.BytesRemaining));
            }

            await Task.Delay(5, Ct);
        }
        Assert.Contains(seen, s => s.Left % (2 * _mb) != 0);        // se miró con ficheros a medias
        Assert.All(seen, s => Assert.InRange(s.After, 12 * _mb - Chunk, 12 * _mb + Chunk));
        Assert.All(seen, s => Assert.InRange(s.Free, 12 * _mb + s.Left - Chunk, 12 * _mb + s.Left + Chunk));
    }

    // La velocidad de verdad: con pausas de por medio, la media sale de lo escrito entre el tiempo trabajado.
    [Theory]
    [InlineData(false, 8, _mb + 1)]      // por el lector compartido
    [InlineData(true, 40, _mb)]           // aislado, por trozos
    [InlineData(false, 40, 200_000)]    // pequeños: cada uno de una vez
    public async Task The_average_comes_from_the_time_it_worked(bool isolated, int files, int size)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = Engines.Create(new EngineSetup { SharedChunk = 64 * 1024, Tap = new IoTap { BeforeWrite = () => Task.Delay(60, Ct) } });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });
        await WaitUntilAsync(async () => (await engine.ShowAsync(target)).Free is not null, "el libre se sabe desde el alta");
        var job = engine.Copy([Show(src, files, size)], [target]);
        await WaitUntilAsync(async () => (await engine.ShowAsync(target)).Average > 0, "velocidad del momento");
        engine.Pause(target);
        await WaitUntilAsync(async () => (await engine.ShowAsync(target)) is { Current: 0 }, "en pausa");
        // Acaba el trozo que tenía entre manos, tarde lo que tarde; desde ahí, en pausa la media ya no se mueve.
        await WaitUntilAsync(async () =>
        {
            var paused = await engine.ShowAsync(target);
            await Task.Delay(1_200, Ct);
            var still = await engine.ShowAsync(target);
            return paused.Average > 0 && (paused.Average, paused.Working) == (still.Average, still.Working);
        }, "la pausa no cuenta");
        engine.Resume(target);
        await job.Completion.WaitAsync(_timeout, Ct);
        var end = await engine.ShowAsync(target);
        Assert.InRange(end.Average * end.Working.TotalSeconds, (double)files * size - 1, (double)files * size + 1);   // cada byte, una vez: la pausa no corta nada
        Assert.Equal(0, end.Current);
    }
}
