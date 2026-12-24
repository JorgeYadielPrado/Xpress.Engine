namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// El disco de origen se va y nadie está delante: se espera sin límite, sin gastar intentos ni pedirle nada, y al volver sigue solo. Y lo
/// que falló por algo pasajero tiene otra vuelta al final.
/// </summary>
public sealed class LostSourceScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Dos discos de origen en carpetas, y el primero se puede sacar. Sus lecturas fallan como en un disco que se saca.</summary>
    private sealed class World : IDisposable
    {
        private readonly TempDir _pc = new("pc");
        private int _reads;
        public string E => Path.Combine(_pc.Path, "E");
        public string F => Path.Combine(_pc.Path, "F");
        public TempDir Dst { get; } = new("dst");
        public int FailedReads => Volatile.Read(ref _reads);
        private volatile bool _gone;

        public World()
        {
            for (var i = 0; i < 8; i++)
            {
                _pc.File($"E/Show/{i}.bin", 600_000 + i, seed: i);
            }

            for (var i = 0; i < 4; i++)
            {
                _pc.File($"F/Otra/{i}.bin", 500_000 + i, seed: 50 + i);
            }
        }

        /// <summary>Windows no deja cambiar de nombre una carpeta con algo abierto dentro: se espera a que lo suelten, que ya nada se lee.</summary>
        public void Pull()
        {
            _gone = true;
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Directory.Move(E, E + "-fuera");
                    return;
                }
                catch (IOException) when (attempt < 200) { Thread.Sleep(10); }
            }
        }

        public void PlugIn() { Directory.Move(E + "-fuera", E); _gone = false; }

        public EngineSetup Setup => new()
        {
            SharedChunk = 64 * 1024,
            SourceProbeEvery = TimeSpan.FromMilliseconds(100),
            DeviceProbeWindow = TimeSpan.FromMilliseconds(50),
            Unplugged = root => _gone && Paths.Comparer.Equals(root, E),   // desde que falla la primera lectura: en Windows la carpeta tarda en irse
            VolumeOf = p => p.StartsWith(E, StringComparison.Ordinal) ? E : p.StartsWith(F, StringComparison.Ordinal) ? F : Path.GetPathRoot(p)!,
            Tap = new IoTap
            {
                BeforeWrite = () => Task.Delay(2, Ct),
                BeforeReadOf = path =>
                {
                    if (!path.StartsWith(E, StringComparison.Ordinal))
                    {
                        return Task.CompletedTask;
                    }

                    if (!_gone)
                    {
                        return Task.Delay(20, Ct);   // que dé tiempo a sacarlo
                    }

                    Interlocked.Increment(ref _reads);
                    throw new IOException("error de E/S");   // no dice que sea de red: al sacar un disco, cualquiera
                },
            },
        };

        public void Dispose() { _pc.Dispose(); Dst.Dispose(); }
    }

    // Se va a mitad. Lo del otro origen acaba; lo suyo espera todo lo que haga falta, casi sin intentarlo; y al volver, sigue.
    [Theory]
    [InlineData(false, true)]     // por el lector compartido
    [InlineData(false, false)]    // pequeños: cada disco los suyos
    [InlineData(true, false)]
    public async Task The_source_leaves_and_comes_back_much_later(bool isolated, bool smallShared)
    {
        using var w = new World();
        await using var engine = Engines.Create(w.Setup);
        var target = await engine.AddTargetAsync(w.Dst.Path, new TargetSetup { Isolated = isolated, SmallFilesShared = smallShared });
        var lost = engine.Copy([Path.Combine(w.E, "Show")], [target], new CopySetup { Retries = 0 });
        await UntilAsync(async () => (await engine.DeliveredAsync(target)).Count >= 2, "va por la mitad");
        w.Pull();
        await UntilAsync(() => Task.FromResult(engine.Seen.Any(e => e is { Kind: "SourceAvailability", Code: "Away" })), "avisa de que se fue");
        var tried = w.FailedReads;

        var other = engine.Copy([Path.Combine(w.F, "Otra")], [target]);
        Assert.Equal(4, (await other.Completion.WaitAsync(_timeout, Ct)).Completed);
        await Task.Delay(1_500, Ct);                              // quince veces lo que tarda en mirarlo
        Assert.False(lost.Completion.IsCompleted);
        Assert.InRange(w.FailedReads - tried, 0, 2);              // no se le pide nada más
        Assert.True((await ((EngineUnderTest)engine).SnapshotAsync()).Readers.Single(r => r.Volume == w.E).IsAway);

        w.PlugIn();
        Assert.Equal(new Outcome(8, 0, 0, 0), await lost.Completion.WaitAsync(_timeout, Ct));
        Assertions.SameTree(Path.Combine(w.E, "Show"), Path.Combine(w.Dst.Path, "Show"));
        Assert.Equal(["Away", "Back"], engine.Seen.Where(e => e.Kind == "SourceAvailability").Select(e => e.Code));
    }

    // Cancelar mientras espera acaba al momento, y lo que se tire después de ese disco, ya de vuelta, se copia.
    [Fact]
    public async Task Cancelled_while_it_waits_and_copied_again_later()
    {
        using var w = new World();
        await using var engine = Engines.Create(w.Setup);
        var target = await engine.AddTargetAsync(w.Dst.Path, new TargetSetup { SmallFilesShared = true });
        var job = engine.Copy([Path.Combine(w.E, "Show")], [target]);
        await UntilAsync(async () => (await engine.DeliveredAsync(target)).Count >= 1, "empezó");
        w.Pull();
        await UntilAsync(() => Task.FromResult(engine.Seen.Any(e => e.Kind == "SourceAvailability")), "se fue");
        job.Cancel();
        Assert.True((await job.Completion.WaitAsync(TimeSpan.FromSeconds(5), Ct)).Cancelled > 0);
        w.PlugIn();
        await engine.Copy([Path.Combine(w.E, "Show")], [target]).Completion.WaitAsync(_timeout, Ct);
        Assertions.SameTree(Path.Combine(w.E, "Show"), Path.Combine(w.Dst.Path, "Show"));
    }

    // Algo estorba a dos ficheros mientras se copia lo demás. Gastan sus intentos, y al final, cuando ya no estorba, entran.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_failed_gets_one_more_chance_at_the_end(bool passes)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 12; i++)
        {
            src.File($"Show/{i:00}.bin", 400_000 + i, seed: i);
        }

        var tries = 0;
        IEngineUnderTest? engine = null;
        TargetRef? target = null;
        var tap = new IoTap
        {
            BeforeReadOf = async path =>
            {
                if (Path.GetFileName(path) is not ("03.bin" or "04.bin"))
                {
                    await Task.Delay(30, Ct);
                    return;
                }
                var others = (await engine!.DeliveredAsync(target!)).Count;
                if (passes && others >= 10)
                {
                    return;   // lo que estorbaba ya no está
                }

                Interlocked.Increment(ref tries);
                throw new IOException("ocupado");
            },
        };
        await using (engine = Engines.Create(new EngineSetup { Tap = tap, DeviceProbeWindow = TimeSpan.FromMilliseconds(20) }))
        {
            target = await engine.AddTargetAsync(a.Path);
            var result = await engine.Copy([Path.Combine(src.Path, "Show")], [target], new CopySetup { Retries = 1, RetryDelays = [TimeSpan.Zero] }).Completion.WaitAsync(_timeout, Ct);
            Assert.Equal(passes ? new Outcome(12, 0, 0, 0) : new Outcome(10, 0, 2, 0), result);
            if (passes)
            {
                Assert.InRange(tries, 2, 4);
            }
            else
            {
                Assert.Equal(6, tries);     // dos cada uno y la última vuelta: una sola
            }
        }
    }

    // El que tiene otro destino parado no retiene la vuelta del que ya acabó lo suyo.
    [Fact]
    public async Task Each_target_has_its_own_last_round()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 4; i++)
        {
            src.File($"Show/{i}.bin", 300_000 + i, seed: i);
        }

        var fails = 0;
        await using var engine = Engines.Create(new EngineSetup
        {
            DeviceProbeWindow = TimeSpan.FromMilliseconds(20),
            Tap = new IoTap { BeforeWriteTo = root => root == a.Path && Interlocked.Increment(ref fails) <= 2 ? throw new IOException("ocupado") : Task.CompletedTask },
        });
        var fine = await engine.AddTargetAsync(a.Path);
        var paused = await engine.AddTargetAsync(b.Path);
        engine.Pause(paused);
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [fine, paused], new CopySetup { Retries = 1, RetryDelays = [TimeSpan.Zero] });
        await UntilAsync(async () => (await engine.DeliveredAsync(fine)).Count == 4, "acaba lo suyo");
        Assert.False(job.Completion.IsCompleted);
        engine.Resume(paused);
        Assert.Equal(8, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(10, Ct);
        }
    }
}
