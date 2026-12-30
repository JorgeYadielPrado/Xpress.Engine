using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Dispatch;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.Watchdog;
using Xpress.Engine.Copy.Tests.Core;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// El vigilante, con las piezas rotas a propósito: quien copia no contesta nunca, o un aviso se pierde. Las piezas de verdad que
/// deciden, un trabajador de mentira y un reloj que se adelanta a mano.
/// </summary>
public sealed class WatchdogTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromMinutes(2);

    public enum Way { Small, Shared, Isolated }

    private sealed record Emit(IReadOnlyList<IFact> Facts) : IRequest<bool>;

    private sealed class Engine : IAsyncDisposable
    {
        private readonly TargetRegistry _targets = new();
        private readonly Rig _rig;
        private readonly TargetConfig _config;
        private long _scan;

        public ManualTime Time { get; } = new();
        public WriteMeter Meter { get; }
        public List<IEffect> Asked { get; } = [];
        public List<TransferEnded> Ended { get; } = [];
        public List<StuckFound> Stuck { get; } = [];
        public bool AnswersWhenCut { get; init; } = true;

        public Engine(Way way)
        {
            _config = new TargetConfig { Read = way == Way.Isolated ? ReadMode.Isolated : ReadMode.Shared, SessionMarker = false };
            Meter = new WriteMeter(Time);
            var routes = new Routes();
            new ProgressFeature(Meter, TimeSpan.FromSeconds(10)).Register(routes);
            new PauseFeature(_targets).Register(routes);
            new TransfersFeature(_targets).Register(routes);
            new FailuresFeature(_targets, new EngineTimings()).Register(routes);
            new DispatchFeature(_targets, Disks.Everywhere(), new MemoryProfile(MemoryPreset.Advanced, MemoryMode.Bounded, 1L << 30, 1L << 28, 0, 0, false), 7 * 1024 * 1024).Register(routes);
            new WatchdogFeature(_limit).Register(routes);
            routes.Request<Emit, bool>((e, turn) => { foreach (var fact in e.Facts) { turn.Publish(fact); } return true; });
            routes.Observe<TransferEnded>(f => { lock (Ended) { Ended.Add(f); } });
            routes.Observe<StuckFound>(f => { lock (Stuck) { Stuck.Add(f); } });
            routes.Effect<WriteFile>(Note);
            routes.Effect<CopyIsolated>(Note);
            routes.Effect<ReadShared>(Note);
            routes.Effect<ForgetTarget>(Note);
            routes.Effect<HoldTarget>(_ => { });
            routes.Effect<StopTarget>(_ => { });
            routes.Effect<LookAtSource>(_ => { });
            routes.Effect<ProbeSource>(probe => _rig!.Post(new SourceProbed(probe.Volume, Responds: true)));
            routes.Effect<StopTransfer>(stop =>
            {
                Note(stop);
                if (AnswersWhenCut)
                {
                    _rig!.Post(new WriteFailed(stop.Id, ReasonCode.Other, null, Cancelled: true));
                }
            });
            _rig = new Rig(routes, Time, (e, _) => throw e);
        }

        private void Note(IEffect effect)
        {
            lock (Asked)
            {
                Asked.Add(effect);
            }
        }

        public async Task<TargetId> TargetAsync()
        {
            var target = _targets.Add(Disks.At("/t"), _config, Guid.NewGuid());
            await _rig.AskAsync(new Emit([new TargetRegistered(target.Id, "/t", target.Config, target.Session),
                new Xpress.Engine.Copy.Features.Jobs.PathsToPlan(new JobId(1), [], [target.Id], new CopyOptions())]));
            return target.Id;
        }

        public Task CopyAsync(TargetId target, string name, long length) => _rig.AskAsync(new Emit([new FilesPlanned(target, name, length, ++_scan).Admitted()]));

        public Task TellAsync(params IFact[] facts) => _rig.AskAsync(new Emit(facts));

        public void Post(ICommand command) => _rig.Post(command);

        /// <summary>Pasa el tiempo a trozos, como pasa de verdad, y se atiende lo que vence.</summary>
        public async Task PassAsync(TimeSpan time, Action? each = null)
        {
            for (var step = TimeSpan.FromSeconds(5); time > TimeSpan.Zero; time -= step)
            {
                each?.Invoke();
                Time.Advance(step);
                await SettleAsync();
            }
        }

        /// <summary>Todo lo que había que atender, atendido (también lo que se observa, que sale al cerrar el lote).</summary>
        public async Task SettleAsync()
        {
            for (var i = 0; i < 3; i++)
            {
                await _rig.AskAsync(new Emit([]));
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
        }

        public int Copies()
        {
            lock (Asked)
            {
                return Asked.Count(e => e is WriteFile or CopyIsolated or ReadShared);
            }
        }
        public bool Has<T>()
        {
            lock (Asked)
            {
                return Asked.OfType<T>().Any();
            }
        }
        public ValueTask DisposeAsync() => _rig.DisposeAsync();
    }

    private sealed record FilesPlanned(TargetId Target, string Name, long Length, long Scan)
    {
        public Xpress.Engine.Copy.Features.Admission.FilesAdmitted Admitted() => new(new JobId(1),
            [new PlannedFile(Target, new Xpress.Engine.Copy.Features.Planning.SourceFile("/v/" + Name, Length, default, "/v"), Name, "/t/" + Name, null)], Scan, true);
    }

    private static long SizeOf(Way way) => way == Way.Small ? 1_000 : 20_000_000;

    // Quien lo copiaba se quedó sin contestar, pero atiende si se le corta: vuelve a copiarse.
    [Theory]
    [InlineData(Way.Small)]
    [InlineData(Way.Shared)]
    [InlineData(Way.Isolated)]
    public async Task A_copy_that_stops_moving_is_cut_and_copied_again(Way way)
    {
        await using var engine = new Engine(way);
        var target = await engine.TargetAsync();
        await engine.CopyAsync(target, "a", SizeOf(way));
        await engine.SettleAsync();
        Assert.Equal(1, engine.Copies());

        await engine.PassAsync(_limit - TimeSpan.FromSeconds(10));
        Assert.Empty(engine.Stuck);
        await engine.PassAsync(TimeSpan.FromSeconds(40));
        Assert.False(Assert.Single(engine.Stuck).Lost);
        // El lector compartido también tiene que decir que acabó: es otra pieza, y aquí sí lo dice.
        if (way == Way.Shared)
        {
            engine.Post(new SharedReadDone(1, Failed: false));
        }

        await engine.SettleAsync();
        Assert.Equal(2, engine.Copies());
        Assert.Empty(engine.Ended);
    }

    // Ni cortándolo contesta: se da por perdido, y el fichero y los siguientes se copian igual.
    [Theory]
    [InlineData(Way.Small)]
    [InlineData(Way.Shared)]
    [InlineData(Way.Isolated)]
    public async Task One_that_never_answers_is_given_up_and_the_file_is_copied_again(Way way)
    {
        await using var engine = new Engine(way) { AnswersWhenCut = false };
        var target = await engine.TargetAsync();
        await engine.CopyAsync(target, "a", SizeOf(way));
        await engine.PassAsync(_limit * 2 + TimeSpan.FromSeconds(60));

        Assert.Equal([false, true], engine.Stuck.Select(s => s.Lost));
        Assert.True(engine.Has<ForgetTarget>());
        Assert.Equal(2, engine.Copies());
        // El segundo que lo copia sí contesta: acaba bien, una sola vez, y sin gastar intentos.
        var id = engine.Stuck[0].Transfers.Single();
        engine.Post(new WriteFinished(id, SizeOf(way)));
        await engine.SettleAsync();
        Assert.Equal(Ending.Completed, Assert.Single(engine.Ended).Ending);
    }

    // Se canceló, y quien tenía que contestar no está: termina como cancelado.
    [Fact]
    public async Task A_cancel_that_nobody_answers_ends_anyway()
    {
        await using var engine = new Engine(Way.Small) { AnswersWhenCut = false };
        var target = await engine.TargetAsync();
        await engine.CopyAsync(target, "a", 1_000);
        await engine.SettleAsync();
        engine.Post(new CancelTarget(target));
        await engine.PassAsync(_limit * 2 + TimeSpan.FromSeconds(60));
        Assert.Equal(Ending.Cancelled, Assert.Single(engine.Ended).Ending);
    }

    // Falló y pidió mirar su origen antes del reintento, y esa respuesta no llegó: nadie lo tiene. Vuelve a la cola.
    [Fact]
    public async Task A_file_that_nobody_has_goes_back_to_the_queue()
    {
        await using var engine = new Engine(Way.Small);
        var target = await engine.TargetAsync();
        await engine.CopyAsync(target, "a", 1_000);
        await engine.SettleAsync();
        var id = engine.Asked.OfType<WriteFile>().Single().Id;
        engine.Post(new WriteFailed(id, ReasonCode.Other, "x", Cancelled: false));
        await engine.SettleAsync();
        await engine.TellAsync(new DeviceCheckDone(target, Responds: true));
        await engine.PassAsync(_limit + TimeSpan.FromSeconds(60));
        Assert.True(Assert.Single(engine.Stuck).Lost);
        Assert.Equal(2, engine.Copies());
    }

    // En pausa no está atascado: ni un disco ni una memoria, ni él solo ni todo, ni a mitad de un fichero ni sin empezar. Y al
    // seguir, los dos minutos empiezan de cero.
    [Theory]
    [CombinatorialPauses]
    public async Task Paused_is_never_stuck(Way way, bool everything, bool copying)
    {
        await using var engine = new Engine(way);
        var target = await engine.TargetAsync();
        ICommand pause = everything ? new PauseAll() : new PauseTarget(target, PauseAt.Now);
        if (!copying)
        {
            engine.Post(pause);
        }

        await engine.CopyAsync(target, "a", SizeOf(way));
        await engine.CopyAsync(target, "b", SizeOf(way));
        await engine.SettleAsync();
        if (copying)
        {
            engine.Post(pause);
            // Uno compartido se corta y vuelve a la cola; el aislado se queda en el mismo byte.
            if (way != Way.Isolated)
            {
                engine.Post(new WriteFailed(FirstOf(engine), ReasonCode.Other, null, Cancelled: true));
            }

            if (way == Way.Shared)
            {
                engine.Post(new SharedReadDone(1, Failed: false));
            }
        }
        await engine.PassAsync(TimeSpan.FromMinutes(10));
        Assert.Empty(engine.Stuck);

        engine.Post(everything ? new ResumeAll() : new ResumeTarget(target));
        await engine.PassAsync(_limit - TimeSpan.FromSeconds(20));
        Assert.Empty(engine.Stuck);
        Assert.True(engine.Copies() > 0);
    }

    private static TransferId FirstOf(Engine engine) => engine.Asked.Select(e => e switch
    {
        WriteFile w => w.Id,
        CopyIsolated c => c.Id,
        ReadShared r => r.Lanes[0].Id,
        _ => default,
    }).First(id => id != default);

    private sealed class CombinatorialPausesAttribute : Xunit.v3.DataAttribute
    {
        public override ValueTask<IReadOnlyCollection<ITheoryDataRow>> GetData(System.Reflection.MethodInfo testMethod, Xunit.Sdk.DisposalTracker disposalTracker) =>
            new([.. from way in Enum.GetValues<Way>() from all in new[] { false, true } from copying in new[] { false, true } select new TheoryDataRow(way, all, copying)]);

        public override bool SupportsDiscoveryEnumeration() => true;
    }

    // Lento, esperando a un disco, en pausa o suspendido el equipo no es estar atascado: no se toca nada en horas.
    [Theory]
    [InlineData("lento")]
    [InlineData("preguntado")]
    [InlineData("pausado")]
    [InlineData("suspendido")]
    [InlineData("detrás")]
    public async Task What_has_a_reason_is_never_touched(string why)
    {
        await using var engine = new Engine(Way.Isolated);
        var target = await engine.TargetAsync();
        if (why == "pausado")
        {
            engine.Post(new PauseTarget(target, PauseAt.Now));
        }

        await engine.CopyAsync(target, "a", 20_000_000);
        await engine.CopyAsync(target, "b", 20_000_000);   // espera a que acabe el primero
        await engine.SettleAsync();
        var id = why == "pausado" ? default : engine.Asked.OfType<CopyIsolated>().Single().Id;
        var ask = why == "preguntado" ? engine.Meter.Asks(target) : null;
        long upTo = 0;
        for (var hour = 0; hour < 3; hour++)
        {
            if (why == "suspendido")
            {
                engine.Time.Advance(TimeSpan.FromHours(8));
                await engine.PassAsync(TimeSpan.FromSeconds(60));
                engine.Meter.Wrote(target, id, 1, ++upTo);
                await engine.PassAsync(TimeSpan.FromSeconds(60));
                continue;
            }
            var ticks = 0;
            await engine.PassAsync(TimeSpan.FromMinutes(20), () =>
            {
                if (why is "lento" or "detrás" && ++ticks % 18 == 0)
                {
                    engine.Meter.Wrote(target, id, 1, ++upTo);   // un byte cada minuto y medio
                }
            });
        }
        Assert.Empty(engine.Stuck);
        ask?.Dispose();
    }
}
