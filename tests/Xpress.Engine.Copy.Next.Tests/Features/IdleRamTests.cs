using System.Diagnostics;
using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Tests.Core;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>La RAM vuelve al sistema al dejar de copiar, y nunca mientras se copia.</summary>
public sealed class IdleRamTests
{
    private static readonly TransferInfo A = new(new TransferId(1), new JobId(1), new TargetId(1), "/a", "/t/a", 1);
    private static readonly TransferInfo B = A with { Id = new TransferId(2) };

    private sealed record Emit(IFact Fact) : IRequest<bool>;

    [Fact]
    public async Task Only_after_a_while_without_copying()
    {
        var (time, routes, returned) = (new ManualTime(), new Routes(), 0);
        new IdleRam().Register(routes);
        routes.Request<Emit, bool>((e, turn) => { turn.Publish(e.Fact); return true; });
        routes.Effect<ReturnRam>(_ => Interlocked.Increment(ref returned));
        await using var rig = new Rig(routes, time, (e, _) => throw e);
        Task Say(IFact fact) => rig.AskAsync(new Emit(fact));
        async Task Wait(TimeSpan by)
        {
            time.Advance(by);
            await Say(new Nothing());   // lo que venció ya se atendió
            await Say(new Nothing());
        }

        await Say(new TransferStarted(A));
        await Say(new TransferStarted(B));
        await Say(new AttemptFailed(A, ReasonCode.Other, null, false));
        await Wait(IdleRam.After * 5);
        Assert.Equal(0, returned);                    // B sigue, aunque vaya lento

        await Say(new TransferRequeued(B));
        await Wait(IdleRam.After / 2);
        await Say(new TransferStarted(A));            // entre dos ficheros no se para nada
        await Wait(IdleRam.After * 5);
        Assert.Equal(0, returned);

        await Say(new TransferEnded(A, "a", Ending.Completed, null, null, WasQueued: true));
        for (var i = 0; i < 500 && Volatile.Read(ref returned) == 0; i++)   // el reloj se pone al cerrar el turno: puede tardar un poco
        {
            await Wait(IdleRam.After);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Assert.Equal(1, returned);
        await Wait(IdleRam.After * 10);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(1, returned);                    // una vez, no cada rato
    }

    private sealed record Nothing : IFact;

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

        static long Used()
        {
            using var me = Process.GetCurrentProcess();
            return me.WorkingSet64 / 1_000_000;
        }
    }

    private sealed class Slow : IIoThrottle
    {
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => Task.Delay(40);
    }
}
