using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Parar un destino deja su fichero esperando en su byte, y sigue desde ahí. Si alguien borra o renombra en él, no se corta nunca; en
/// pausa, solo si estorba a los demás. Se comprueba contando: a cada destino se le escribe cada byte una sola vez.
/// </summary>
public sealed class HoldScenarios
{
    private const int _chunk = 256 * 1024;
    private const int _big = 24 * _chunk + 17;
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Cuenta lo que se escribe en cada destino y lo que se lee. Se puede hacer lento o parar.</summary>
    private sealed class Counted(int writeMs) : IIoThrottle, IDeviceProbe
    {
        private readonly ConcurrentDictionary<TargetId, long> _written = new();
        private long _read;
        public volatile Task Stuck = Task.CompletedTask;
        public volatile string? Away;
        public long Read => Interlocked.Read(ref _read);
        public long Of(CopyTarget target) => _written.GetValueOrDefault(target.Id);

        public Task BeforeReadAsync(string path, int size)
        {
            Interlocked.Add(ref _read, size);
            return Task.CompletedTask;
        }

        public async Task BeforeWriteAsync(TargetId target, int size)
        {
            await Task.Delay(writeMs);
            await Stuck;
            _written.AddOrUpdate(target, size, (_, before) => before + size);
        }

        public bool RootExists(string root) => root != Away && Disks.Presence.RootExists(root);
        public bool Responds(string root) => root != Away && Disks.Presence.Responds(root);
        public long? FreeSpace(string root) => Disks.Presence.FreeSpace(root);
    }

    private static CopyEngine Create(Counted io, long? ram = null, TimeSpan? stall = null) => CopyEngine.Create(new EngineOptions
    {
        SharedChunk = _chunk,
        StallTimeout = stall ?? TimeSpan.FromSeconds(30),
        Memory = ram is { } all ? new MemoryOptions { SharedRam = all, ProcessRam = _chunk, ExtraRam = 0 } : new MemoryOptions(),
    }, new EngineServices { Throttle = io, Devices = io });

    private static int Partials(string root) => Directory.EnumerateFiles(root, "*.xpart", SearchOption.AllDirectories).Count();

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var limit = DateTime.UtcNow + _timeout;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó: " + what);
            await Task.Delay(5, Ct);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task What_is_being_written_waits_in_its_byte_and_goes_on(bool isolated, bool touched)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var io = new Counted(writeMs: 10);
        await using var engine = Create(io);
        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared, Isolated = new IsolatedRead(_chunk) });
        var file = src.File("a.mkv", _big);
        var job = engine.Copy([file], [target]);
        await UntilAsync(() => io.Of(target) > 4 * _chunk, "va a medias");

        TargetChange? change = null;
        if (touched)
        {
            change = await target.ChangeAsync(["otra"], cancel: Ct);
        }
        else
        {
            target.Pause();
        }

        if (!touched)
        {
            await Task.Delay(100, Ct);
        }

        var at = io.Of(target);
        await Task.Delay(1_500, Ct);                               // más que el margen: nadie lo necesita, así que ni se suelta la RAM
        Assert.Equal(at, io.Of(target));
        Assert.InRange(at, 1, _big - 1);
        Assert.Equal(1, Partials(dst.Path));
        Assert.Equal(!touched, await target.IsPausedAsync());
        if (touched)
        {
            // Es cosa interna: ni se ve en pausa, ni avisa de nada.
            var seen = await engine.SnapshotAsync();
            Assert.False(seen.Targets[0].IsPaused || seen.Targets[0].IsPausing || seen.Targets[0].IsSlow || seen.IsPaused);
            Assert.DoesNotContain(seen.Readers, r => r.State is ReaderState.WaitingTargets or ReaderState.Paused);
        }

        if (change is not null)
        {
            await change.DisposeAsync();
        }
        else
        {
            target.Resume();
        }

        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.mkv"));
        Assert.Equal((_big, _big), (io.Of(target), io.Read));        // ni un byte dos veces
    }

    // Con tan poca RAM que el lector lo espera: los demás acaban. Quien borra conserva su parcial y sigue donde iba; el pausado se corta.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task In_the_way_it_lets_the_others_go_on(bool touched)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 3; i++)
        {
            src.File($"Show/{i}.mkv", _big + i, seed: i);
        }

        var show = Path.Combine(src.Path, "Show");
        var io = new Counted(writeMs: 3);
        await using var engine = Create(io, ram: 4 * _chunk);
        var (going, stopped) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
        var job = engine.Copy([show], [going, stopped]);
        await UntilAsync(() => io.Of(stopped) > 4 * _chunk, "va a medias");

        TargetChange? change = null;
        if (touched)
        {
            change = await stopped.ChangeAsync(["otra"], cancel: Ct);
        }
        else
        {
            stopped.Pause();
        }

        var total = 3L * _big + 3;
        await UntilAsync(() => io.Of(going) == total, "el otro acaba");
        Assert.Equal(touched ? 1 : 0, Partials(b.Path));
        if (touched)
        {
            Assert.True((await engine.SnapshotAsync()).Targets.Single(t => t.Id == stopped.Id).ProgressDone > 0);   // la barra no retrocede
        }

        if (change is not null)
        {
            await change.DisposeAsync();
        }
        else
        {
            stopped.Resume();
        }

        Assert.Equal(6, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assertions.SameTree(show, Path.Combine(b.Path, "Show"));
        Assertions.NoPartials(b.Path);
        if (touched)
        {
            Assert.Equal(total, io.Of(stopped));
        }
        else
        {
            Assert.True(io.Of(stopped) > total);
        }

        await UntilAsync(() => engine.SnapshotAsync().GetAwaiter().GetResult().RamInUse == 0, "la RAM vuelve");
    }

    // El fichero no cabe en su RAM y el lector lo espera, pero nadie más lo necesita: ni se corta ni se relee. Si llega otro que sí, le deja paso.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paused_alone_it_is_not_cut_until_someone_needs_the_reader(bool someone)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var (file, other) = (src.File("a.mkv", _big), src.File("b.mkv", _big, seed: 1));
        var io = new Counted(writeMs: 3);
        await using var engine = Create(io, ram: 4 * _chunk);
        var (stopped, going) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
        var job = engine.Copy([file], [stopped]);
        await UntilAsync(() => io.Of(stopped) > 4 * _chunk, "va a medias");
        stopped.Pause();
        await Task.Delay(1_500, Ct);                               // más que el margen
        Assert.Equal(1, Partials(a.Path));

        if (someone)
        {
            Assert.Equal(1, (await engine.Copy([other], [going]).Completion.WaitAsync(_timeout, Ct)).Completed);
            Assert.Equal(0, Partials(a.Path));
        }
        stopped.Resume();
        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        Assertions.SameFile(file, Path.Combine(a.Path, "a.mkv"));
        if (!someone)
        {
            Assert.Equal((_big, _big), (io.Of(stopped), io.Read));   // ni un byte dos veces
        }
    }

    // Con el parcial esperando pasa de todo: se cancela, se cierra el motor, cambia el origen, o se va el disco.
    [Theory]
    [InlineData("cancelar")]
    [InlineData("cerrar")]
    [InlineData("origen")]
    [InlineData("disco")]
    public async Task While_it_waits_anything_can_happen(string what)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var file = src.File("a.mkv", _big);
        var io = new Counted(writeMs: 3);
        var engine = Create(io, ram: 4 * _chunk);
        try
        {
            var (going, stopped) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
            var job = engine.Copy([file], [going, stopped], new CopyOptions { RetryDelays = [TimeSpan.FromMilliseconds(10)] });
            await UntilAsync(() => io.Of(stopped) > 4 * _chunk, "va a medias");
            var change = await stopped.ChangeAsync(["otra"], cancel: Ct);
            await UntilAsync(() => File.Exists(Path.Combine(a.Path, "a.mkv")), "el otro acaba");
            Assert.Equal(1, Partials(b.Path));
            switch (what)
            {
                case "cancelar":
                    stopped.Cancel();
                    Assert.Equal((1, 1), await job.Completion.WaitAsync(_timeout, Ct) is var r ? (r.Completed, r.Cancelled) : default);
                    Assertions.NoPartials(b.Path);
                    return;
                case "cerrar":
                    await engine.DisposeAsync().AsTask().WaitAsync(_timeout, Ct);
                    Assert.Equal(1, (await job.Completion).Cancelled);
                    Assertions.NoPartials(b.Path);
                    return;
                case "origen":
                    src.File("a.mkv", _big + 1_000, seed: 9);
                    break;
                case "disco":
                    io.Away = b.Path;
                    await UntilAsync(() => !stopped.IsConnectedAsync().GetAwaiter().GetResult(), "se nota que se fue");
                    io.Away = null;
                    await UntilAsync(() => stopped.IsConnectedAsync().GetAwaiter().GetResult(), "vuelve");
                    break;
            }
            await change.DisposeAsync();
            Assert.Equal(2, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
            Assertions.SameFile(file, Path.Combine(b.Path, "a.mkv"));
            Assertions.NoPartials(b.Path);
        }
        finally
        {
            await engine.DisposeAsync();
        }
    }

    // Se tiran más cosas mientras se copia: al comprobar qué hay ya, el disco espera un momento. Ni se corta nada, ni se lee dos veces.
    [Fact]
    public async Task Dropping_more_while_copying_checks_without_cutting_or_reading_twice()
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        for (var i = 0; i < 6; i++)
        {
            src.File($"Show/{i}.mkv", _big + i, seed: i);
        }

        for (var i = 0; i < 300; i++)
        {
            src.File($"Old/{i:000}.bin", 100, seed: i);
        }

        var io = new Counted(writeMs: 2);
        await using var engine = Create(io);
        var (one, two) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path));
        await engine.Copy([Path.Combine(src.Path, "Old")], [one, two]).Completion.WaitAsync(_timeout, Ct);
        var (read, first) = (io.Read, io.Of(one));
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [one, two]);
        var more = new List<CopyJob>();
        for (var i = 0; i < 8; i++)
        {
            await Task.Delay(60, Ct);
            more.Add(engine.Copy([Path.Combine(src.Path, "Old")], [i % 2 == 0 ? one : two]));   // ya están: solo se comprueba
        }
        Assert.Equal(12, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
        foreach (var again in more)
        {
            Assert.Equal(300, (await again.Completion.WaitAsync(_timeout, Ct)).Skipped);
        }

        var total = 6L * _big + 15;
        Assert.Equal((total, total), (io.Of(one) - first, io.Read - read));
        Assert.DoesNotContain((await engine.SnapshotAsync()).Targets, t => t.IsPaused);
    }

    // Quien borra empieza cuando ya no se escribe nada; una escritura colgada no lo retiene más que su plazo.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Touching_waits_for_the_chunk_in_hand_but_not_forever(bool hangs)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var io = new Counted(writeMs: 1);
        await using var engine = Create(io, stall: hangs ? TimeSpan.FromMilliseconds(500) : null);
        var target = await engine.AddTargetAsync(dst.Path);
        var job = engine.Copy([src.File("a.mkv", _big)], [target]);
        await UntilAsync(() => io.Of(target) > 2 * _chunk, "va a medias");
        var stuck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        io.Stuck = stuck.Task;
        await Task.Delay(50, Ct);
        var change = target.ChangeAsync(["otra"], cancel: Ct);
        await Task.Delay(150, Ct);
        Assert.False(change.IsCompleted);
        if (!hangs)
        {
            stuck.SetResult();
        }

        await using (await change.WaitAsync(TimeSpan.FromSeconds(5), Ct))
        {
            stuck.TrySetResult();
        }

        Assert.Equal(1, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
    }
}
