using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Pipeline;
using Xpress.Engine.Copy.Next.Features.Targets;

namespace Xpress.Engine.Copy.Next.Features.Pause;

/// <summary>
/// La pausa de cada destino y la general. Publica <see cref="TargetGateChanged"/> cuando cambia lo que un
/// destino puede hacer; si tiene que parar ya, pide cortar lo que escribe (<see cref="StopTarget"/>), y lo
/// cortado vuelve a la cola sin gastar nada. Un destino pausado nunca frena a los demás.
/// </summary>
internal sealed class PauseFeature
{
    private readonly Dictionary<TargetId, PauseRules> _targets = [];
    private bool _engine;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) => Set(f.Id, PauseRules.Running(_engine), turn, force: true));
        routes.Command<PauseTarget>((c, turn) => Change(c.Target, p => p.Pause(c.At), turn));
        routes.Command<ResumeTarget>((c, turn) => Change(c.Target, p => p.Resume(), turn));
        routes.Command<PauseAll>((_, turn) => SetEngine(true, turn));
        routes.Command<ResumeAll>((_, turn) => SetEngine(false, turn));
        routes.Request<GetPaused, bool>((r, _) =>
            r.Target is { } id ? _targets.TryGetValue(id, out var p) && p.ShownPaused : _engine);
    }

    private void SetEngine(bool paused, Turn turn)
    {
        if (_engine == paused) return;
        _engine = paused;
        foreach (var id in _targets.Keys.ToList()) Change(id, p => p.WithEngine(paused), turn);
    }

    private void Change(TargetId id, Func<PauseRules, PauseRules> change, Turn turn)
    {
        if (_targets.TryGetValue(id, out var before)) Set(id, change(before), turn, force: false);
    }

    private void Set(TargetId id, PauseRules after, Turn turn, bool force)
    {
        var before = _targets.GetValueOrDefault(id);
        _targets[id] = after;
        if (!force && before is not null && before.CanStartFile == after.CanStartFile && before.MustStop == after.MustStop) return;
        turn.Publish(new TargetGateChanged(id, after.CanStartFile, after.MustStop));
        if (after.MustStop && before?.MustStop != true) turn.Run(new StopTarget(id));
    }
}
