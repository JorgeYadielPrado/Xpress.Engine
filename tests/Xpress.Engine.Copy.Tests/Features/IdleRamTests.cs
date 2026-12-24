using System.Diagnostics;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Memory;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Tests.Core;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>La RAM vuelve al sistema al dejar de copiar, y nunca mientras se copia.</summary>
public sealed class IdleRamTests
{
    private static readonly TransferInfo _a = new(new TransferId(1), new JobId(1), new TargetId(1), "/a", "/t/a", 1);
    private static readonly TransferInfo _b = _a with { Id = new TransferId(2) };

    private sealed record Emit(IFact Fact) : IRequest<bool>;

    [Fact]
    public async Task Only_after_a_while_without_copying()
    {
        var (time, routes, returned, trimmed) = (new ManualTime(), new Routes(), 0, 0);
        new IdleRam().Register(routes);
        routes.Request<Emit, bool>((e, turn) => { turn.Publish(e.Fact); return true; });
        routes.Effect<ReturnRam>(_ => Interlocked.Increment(ref returned));
        routes.Effect<TrimRam>(_ => Interlocked.Increment(ref trimmed));
        await using var rig = new Rig(routes, time, (e, _) => throw e);
        Task Say(IFact fact) => rig.AskAsync(new Emit(fact));
        async Task Wait(TimeSpan by)
        {
            time.Advance(by);
            await Say(new Nothing());   // lo que venció ya se atendió
            await Say(new Nothing());
        }

        await Say(new TransferStarted(_a));
        await Say(new TransferStarted(_b));
        await Say(new AttemptFailed(_a, ReasonCode.Other, null, false));
        await Wait(IdleRam.After * 5);
        Assert.Equal(0, returned);                    // B sigue, aunque vaya lento

        await Say(new TransferRequeued(_b));
        await Wait(IdleRam.After / 2);
        await Say(new TransferStarted(_a));            // entre dos ficheros no se para nada
        await Wait(IdleRam.After * 5);
        Assert.Equal(0, returned);

        await Say(new TransferEnded(_a, "a", Ending.Completed, null, null, WasQueued: true));
        for (var i = 0; i < 500 && Volatile.Read(ref returned) == 0; i++)   // el reloj se pone al cerrar el turno: puede tardar un poco
        {
            await Wait(IdleRam.After);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Assert.Equal(1, returned);
        await Wait(IdleRam.After * 10);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(1, returned);                    // una vez, no cada rato
        Assert.InRange(trimmed, 1, 10);               // y mientras se copiaba, la que sobraba
    }

    private sealed record Nothing : IFact;

    // Un disco lento llena la RAM, acaba, y otros siguen copiando: la suya vuelve sin esperar al final, y la copia casi no se para.
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_no_longer_used_goes_back_while_copying(bool native)
    {
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        var slow = new Slow();
        await using var engine = CopyEngine.Create(new EngineOptions { Memory = new MemoryOptions { Blocks = native ? BlockMemory.Native : BlockMemory.Managed } },
            new EngineServices { Throttle = slow, Volumes = new ByFolder(src.Path) });
        var (one, two) = (await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path, new TargetConfig { MaxRam = 40_000_000 }));
        slow.Slowest = two.Id;
        var before = Used();
        var big = engine.Copy([src.File("one/a.bin", 300_000_000)], [one]);
        var many = engine.Copy(Enumerable.Range(0, 12).Select(i => src.File($"two/{i:00}.bin", 40_000_000, seed: i)).ToList(), [two], new CopyOptions());
        await big.Completion;
        var top = Used();
        await Task.Delay(IdleRam.TrimEvery * 2.2, TestContext.Current.CancellationToken);
        var (after, inUse) = (Used(), (await engine.SnapshotAsync()).RamInUse / 1_000_000);
        var copying = !many.Completion.IsCompleted;
        var pauses = GC.GetGCMemoryInfo(GCKind.FullBlocking).PauseDurations[0].TotalMilliseconds;
        many.Cancel();
        TestContext.Current.TestOutputHelper?.WriteLine($"{(native ? "nativa" : "normal")}: antes {before} MB, lleno {top} MB, copiando aún ({copying}) {after} MB con {inUse} en uso, última parada {pauses:0.0} ms");
        Assert.True(copying && after < before + inUse + 100, $"{top} → {after} MB, con {inUse} en uso");
    }

    // Uno aislado tiene sus trozos por fichero: los de cada uno que acaba vuelven mientras copia el siguiente.
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_isolated_one_does_not_pile_it_up(bool native)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        for (var i = 0; i < 12; i++)
        {
            src.File($"Show/{i:00}.bin", 60_000_000, seed: i);
        }

        await using var engine = CopyEngine.Create(new EngineOptions { Memory = new MemoryOptions { Blocks = native ? BlockMemory.Native : BlockMemory.Managed } },
            new EngineServices { Throttle = new Slow() });
        var before = Used();
        var job = engine.Copy([Path.Combine(src.Path, "Show")], [await engine.AddTargetAsync(dst.Path, new TargetConfig { Read = ReadMode.Isolated })]);
        var seen = new List<long>();
        while (!job.Completion.IsCompleted)
        {
            seen.Add(Used());
            await Task.Delay(1_000, TestContext.Current.CancellationToken);
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{(native ? "nativa" : "normal")}, aislado: antes {before} MB, cada segundo {string.Join(' ', seen)}");
    }

    private sealed class ByFolder(string root) : IVolumes
    {
        public string RootOf(string fullPath) => Path.Combine(root, Path.GetRelativePath(root, fullPath).Split(Path.DirectorySeparatorChar)[0]);
    }

    private static long Used()
    {
        using var me = Process.GetCurrentProcess();
        return me.WorkingSet64 / 1_000_000;
    }

    // A mano: lo que ocupa el proceso antes, copiando y después, con un disco lento que lo deja todo en la RAM.
    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_process_gives_it_back(bool native)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 300_000_000);
        await using var engine = CopyEngine.Create(new EngineOptions { Memory = new MemoryOptions { Blocks = native ? BlockMemory.Native : BlockMemory.Managed } },
            new EngineServices { Throttle = new Slow() });
        var target = await engine.AddTargetAsync(dst.Path);
        var (before, top) = (Used(), 0L);
        var job = engine.Copy([file], [target]);
        while (!job.Completion.IsCompleted)
        {
            top = Math.Max(top, Used());
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        var end = Used();
        await Task.Delay(IdleRam.After + TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        Assert.True(Used() < before + (top - before) / 3, $"Copiando {top} MB, en reposo {Used()} MB");
        TestContext.Current.TestOutputHelper?.WriteLine($"{(native ? "nativa" : "normal")}: antes {before} MB, copiando {top} MB, al acabar {end} MB, en reposo {Used()} MB");
    }

    private sealed class Slow : IIoThrottle
    {
        public TargetId Slowest { get; set; }
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Task.Delay(target == Slowest ? 400 : 40);
    }
}
