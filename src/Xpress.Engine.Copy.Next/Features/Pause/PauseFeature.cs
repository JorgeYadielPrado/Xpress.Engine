using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Changes;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Pipeline;
using Xpress.Engine.Copy.Next.Features.Progress;
using Xpress.Engine.Copy.Next.Features.Targets;

namespace Xpress.Engine.Copy.Next.Features.Pause;

/// <summary>
/// La pausa de cada destino y la general, más las paradas forzadas (desconectado, sin marca aún). Publica <see cref="TargetGatesChanged"/> cuando cambia lo que un
/// destino puede hacer; si tiene que parar ya, pide cortar lo que escribe (<see cref="StopTarget"/>), y lo
/// cortado vuelve a la cola sin gastar nada. Uno aislado no se corta: se queda en el mismo byte (<see cref="HoldTarget"/>). Un destino pausado nunca frena a los demás.
/// </summary>
internal sealed class PauseFeature(TargetRegistry targets)
{
    private bool _engine;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) => Publish([Set(f.Id, PauseRules.Running(_engine, f.Config.SessionMarker, f.Config.Read == ReadMode.Isolated), turn, force: true)], turn));
        routes.Fact<TargetReadiness>((f, turn) => Change(f.Target, p => p.WithReadiness(f.Online, f.Marked), turn));
        routes.Fact<ChangeStarted>((f, turn) => Change(f.Target, p => p.WithChange(1), turn));
        routes.Fact<ChangeEnded>((f, turn) => Change(f.Target, p => p.WithChange(-1), turn));
        routes.Fact<PhotoTaken>((f, _) =>
        {
            f.Draft.IsPaused = _engine;
            foreach (var (id, target) in targets.All) f.Draft.Of(id).IsPaused = target.Gate.ShownPaused;
        });
        routes.Command<PauseTarget>((c, turn) => Change(c.Target, p => p.Pause(c.At), turn));
        routes.Command<ResumeTarget>((c, turn) => Change(c.Target, p => p.Resume(), turn));
        routes.Command<PauseAll>((_, turn) => SetEngine(true, turn));
        routes.Command<ResumeAll>((_, turn) => SetEngine(false, turn));
        routes.Request<GetPaused, bool>((r, _) =>
            r.Target is { } id ? targets.Find(id) is { Gate.ShownPaused: true } : _engine);
    }

    private void SetEngine(bool paused, Turn turn)
    {
        if (_engine == paused) return;
        _engine = paused;
        Publish([.. targets.All.ToList().Select(t => Set(t.Key, t.Value.Gate.WithEngine(paused), turn, force: false))], turn);
    }

    private void Change(TargetId id, Func<PauseRules, PauseRules> change, Turn turn)
    {
        if (targets.Find(id) is { } target) Publish([Set(id, change(target.Gate), turn, force: false)], turn);
    }

    /// <summary>Guarda la pausa nueva; si cambia lo que puede hacer, devuelve su puerta (y si tiene que parar, lo corta).</summary>
    private TargetGate? Set(TargetId id, PauseRules after, Turn turn, bool force)
    {
        if (targets.Find(id) is not { } target) return null;
        var before = target.Gate;
        target.Gate = after;
        if (!force && before.CanStartFile == after.CanStartFile && before.MustStop == after.MustStop && before.MustHold == after.MustHold) return null;
        if (after.MustStop && (force || !before.MustStop)) turn.Run(new StopTarget(id));
        if (after.MustHold != before.MustHold || (force && after.MustHold)) turn.Run(new HoldTarget(id, after.MustHold));
        return new TargetGate(id, after.CanStartFile, after.MustStop || after.MustHold);
    }

    private static void Publish(IReadOnlyList<TargetGate?> gates, Turn turn)
    {
        List<TargetGate> changed = [.. gates.OfType<TargetGate>()];
        if (changed.Count > 0) turn.Publish(new TargetGatesChanged(changed));
    }
}
