namespace Xpress.Engine.Copy.Next.Tests.Oracle.Scenarios;

/// <summary>
/// El motor no se cae ni se queda parado por ningún error, tampoco por uno que nadie esperaba: falla lo que lo tuvo, la tirada
/// termina, y lo siguiente se copia.
/// </summary>
public sealed class NeverFallsScenarios
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Exception Strange(int kind) => kind switch
    {
        0 => new InvalidOperationException("raro"),
        1 => new NullReferenceException(),
        2 => new OutOfMemoryException(),
        _ => new ObjectDisposedException("algo"),
    };

    public static TheoryData<EngineFactory, bool, bool, int> Cases()
    {
        var data = new TheoryData<EngineFactory, bool, bool, int>();
        foreach (var engines in Engines.Factories)
            foreach (var isolated in new[] { false, true })
                foreach (var reading in new[] { false, true })
                    for (var kind = 0; kind < 4; kind++) data.Add(engines, isolated, reading, kind);
        return data;
    }

    // Un error cualquiera al leer o al escribir uno grande y uno pequeño: fallan ellos, y nada más.
    [Theory, MemberData(nameof(Cases))]
    public async Task A_strange_error_while_copying_fails_that_file_only(EngineFactory engines, bool isolated, bool reading, int kind)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var broken = true;
        Task Fail() => Volatile.Read(ref broken) ? throw Strange(kind) : Task.CompletedTask;
        var tap = reading ? new IoTap { BeforeRead = Fail } : new IoTap { BeforeWrite = Fail };
        await using var engine = engines.Create(new EngineSetup { Tap = tap, DeviceProbeWindow = TimeSpan.FromMilliseconds(50) });
        var target = await engine.AddTargetAsync(dst.Path, new TargetSetup { Isolated = isolated });
        var fast = new CopySetup { Retries = 1, RetryDelays = [TimeSpan.Zero] };

        var bad = await engine.Copy([src.File("grande.bin", 3_000_000), src.File("foto.jpg", 5_000)], [target], fast).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal((0, 2), (bad.Completed, bad.Failed));
        Assertions.NoPartials(dst.Path);

        Volatile.Write(ref broken, false);
        var good = src.File("bien.bin", 3_000_001);
        Assert.Equal(1, (await engine.Copy([good], [target], fast).Completion.WaitAsync(Timeout, Ct)).Completed);
        Assertions.SameFile(good, Path.Combine(dst.Path, "bien.bin"));
        // El viejo no devuelve la RAM de un trozo si el freno de diagnóstico falla al leer: es solo de pruebas, y está congelado.
        if (engine.Name == "new") Assert.Equal(0, engine.RamInUse);
    }

    private sealed class BadProbe : IDeviceProbe, IMemoryProbe
    {
        public volatile bool Broken;
        public bool RootExists(string root) => Broken ? throw new InvalidOperationException("raro") : SystemDevices.Instance.RootExists(root);
        public bool Responds(string root) => RootExists(root);
        public long? FreeSpace(string root) => RootExists(root) ? SystemDevices.Instance.FreeSpace(root) : null;
        public long? AvailableRam() => Broken ? throw new InvalidOperationException("raro") : null;
    }

    private sealed class BadPieces : IFileFilter, IHistorySink, IJournalStore, IRecycleBin
    {
        private static InvalidOperationException Bad() => new("raro");
        public bool IncludeFolder(string fullPath, FileAttributes attributes) => true;
        public bool IncludeFile(string fullPath, FileAttributes attributes, long length) => !fullPath.Contains("filtro", StringComparison.Ordinal) ? true : throw Bad();
        public void Write(HistoryEntry entry) => throw Bad();
        public void Save(SavedSession session) => throw Bad();
        public void Clear() => throw Bad();
        public void Recycle(string path) => throw Bad();
    }

    // Todo lo que la app puede enchufar falla a la vez: la copia sigue, y lo que dependía de eso se dice.
    [Fact]
    public async Task Pieces_of_the_app_that_fail_never_stop_the_engine()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var (probe, pieces) = (new BadProbe(), new BadPieces());
        await using var engine = CopyEngine.Create(null, new EngineServices
        {
            Devices = probe, Memory = probe, Filter = pieces, History = pieces, Journal = pieces, RecycleBin = pieces,
        });
        var target = await engine.AddTargetAsync(dst.Path);
        src.File("filtro/a.bin", 1_000);
        Assert.Equal(1, (await engine.Copy([Path.Combine(src.Path, "filtro")], [target]).Completion.WaitAsync(Timeout, Ct)).Failed);

        var moved = await engine.Copy([src.File("mover.bin", 2_000_000)], [target], new CopyOptions { Move = new MoveOptions { Removal = SourceRemoval.Recycle } }).Completion.WaitAsync(Timeout, Ct);
        Assert.Equal((1, 0, 1), (moved.Completed, moved.SourcesRemoved, moved.SourcesKept));
        Assert.True(File.Exists(Path.Combine(src.Path, "mover.bin")));

        // El código de la app para la estructura falla: lo ve quien llama, y no queda una tirada sin acabar.
        Assert.Throws<InvalidOperationException>(() => engine.Copy([src.File("b.bin", 10)], [target], new CopyOptions { StructureOf = _ => throw new InvalidOperationException("raro") }));

        probe.Broken = true;
        await Task.Delay(2_500, Ct);
        probe.Broken = false;
        var again = src.File("otra.bin", 2_000_001);
        await UntilAsync(() => target.IsConnectedAsync(), "sigue vigilando");
        Assert.Equal(1, (await engine.Copy([again], [target]).Completion.WaitAsync(Timeout, Ct)).Completed);
    }

    // Mirar un disco da un error raro una vez: la vigilancia sigue, y se entera de que se va y de que vuelve.
    [Theory, MemberData(nameof(Engines.All), MemberType = typeof(Engines))]
    public async Task A_strange_error_while_watching_the_disks_does_not_stop_the_watch(EngineFactory engines)
    {
        using var dst = new TempDir("dst");
        var (away, broken) = (false, false);
        await using var engine = engines.Create(new EngineSetup
        {
            Unplugged = _ => Volatile.Read(ref broken) ? throw Strange(0) : Volatile.Read(ref away),
        });
        var target = await engine.AddTargetAsync(dst.Path);
        Volatile.Write(ref broken, true);
        await Task.Delay(2_500, Ct);
        Volatile.Write(ref broken, false);
        Volatile.Write(ref away, true);
        await UntilAsync(async () => !await engine.IsConnectedAsync(target), "se entera de que se fue");
    }

    private static async Task UntilAsync(Func<Task<bool>> condition, string what)
    {
        var limit = DateTime.UtcNow + Timeout;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < limit, $"No llegó: {what}");
            await Task.Delay(20, Ct);
        }
    }
}
