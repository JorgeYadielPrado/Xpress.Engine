using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Targets;

namespace Xpress.Engine.Copy.Features.Pause;

/// <summary>
/// La pausa de cada destino y la general, más las paradas forzadas (desconectado, sin marca aún). Publica <see cref="TargetGatesChanged"/> cuando cambia lo que un
/// destino puede hacer. Parado, lo que escribe se queda en el mismo byte (<see cref="HoldTarget"/>); solo se corta
/// (<see cref="StopTarget"/>) si el dispositivo no está, y entonces vuelve a la cola sin gastar nada. Un destino pausado nunca frena a los demás.
/// </summary>
internal sealed class PauseFeature(TargetRegistry targets, TimeSpan? limit = null)
{
    private bool _engine;
    private TimeSpan? _limit = limit;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) => Publish([Set(f.Id, PauseRules.Running(_engine, f.Config.SessionMarker, targets.Find(f.Id) is { Device.Can.StopsMidFile: false }), turn, force: true)], turn));
        routes.Fact<TargetReadiness>((f, turn) => Change(f.Target, p => p.WithReadiness(f.Online, f.Marked), turn));
        routes.Fact<ChangeStarted>((f, turn) => Change(f.Target, p => p.WithChange(1), turn));
        routes.Fact<ChangeEnded>((f, turn) => Change(f.Target, p => p.WithChange(-1), turn));
        routes.Command<StopAMoment>((c, turn) =>
        {
            Touch(c.Targets, 1, turn);
            turn.Run(new WhenQuiet(c.Targets, c.Quiet));
        });
        routes.Command<GoOn>((c, turn) => Touch(c.Targets, -1, turn));
        routes.Fact<PhotoTaken>((f, _) =>
        {
            f.Draft.IsPaused = _engine;
            foreach (var (id, target) in targets.All)
            {
                (f.Draft.Of(id).IsPaused, f.Draft.Of(id).PausesAtNextFile) = (target.Gate.ShownPaused, target.Gate is { NextFile: true, MustHold: false });
            }
        });
        routes.Command<PauseTarget>((c, turn) =>
        {
            Change(c.Target, p => p.Pause(c.At), turn);
            Count(c.Target, turn);
        });
        routes.Command<ResumeTarget>((c, turn) => Resume(c.Target, turn));
        routes.Command<SetPauseLimit>((c, turn) =>
        {
            _limit = c.Limit;
            foreach (var (id, target) in targets.All)
            {
                if (target.Gate.ByItself)
                {
                    Count(id, turn);
                }
            }

            if (_engine)
            {
                Count(null, turn);
            }

            turn.Publish(new PauseLimitChanged(c.Limit));
        });
        routes.Command<PauseDue>((c, turn) =>
        {
            // El reloj de esa pausa se quita al reanudar: si llega, sigue puesta.
            if (c.Target is { } id)
            {
                Resume(id, turn);
            }
            else
            {
                SetEngine(false, turn);
            }

            turn.Publish(new PauseRanOut(c.Target));
        });
        routes.Command<PauseAll>((_, turn) => SetEngine(true, turn));
        routes.Command<ResumeAll>((_, turn) => SetEngine(false, turn));
        routes.Request<GetPaused, bool>((r, _) =>
            r.Target is { } id ? targets.Find(id) is { Gate.ShownPaused: true } : _engine);
    }

    private void SetEngine(bool paused, Turn turn)
    {
        if (_engine == paused)
        {
            return;
        }

        _engine = paused;
        if (paused)
        {
            Count(null, turn);
        }
        else
        {
            turn.CancelTimer(new Clock(null));
        }

        Publish([.. targets.All.ToList().Select(t => Set(t.Key, t.Value.Gate.WithEngine(paused), turn, force: false))], turn);
    }

    /// <summary>La pausa interna, de todos a la vez.</summary>
    private void Touch(IReadOnlyCollection<TargetId> ids, int more, Turn turn) => Publish(
        [.. ids.Select(id => targets.Find(id) is { } target ? Set(id, target.Gate.WithChange(more), turn, force: false) : null)], turn);

    private void Resume(TargetId id, Turn turn)
    {
        turn.CancelTimer(new Clock(id));
        Change(id, p => p.Resume(), turn);
    }

    /// <summary>Empieza a contar una pausa (la de un destino o, sin él, la general), si tiene límite.</summary>
    private void Count(TargetId? target, Turn turn)
    {
        if (_limit is { } limit)
        {
            turn.After(limit, new PauseDue(target), new Clock(target));
        }
        else
        {
            turn.CancelTimer(new Clock(target));
        }
    }

    /// <summary>La clave del reloj de una pausa en el temporizador central.</summary>
    private readonly record struct Clock(TargetId? Target);

    private void Change(TargetId id, Func<PauseRules, PauseRules> change, Turn turn)
    {
        if (targets.Find(id) is { } target)
        {
            Publish([Set(id, change(target.Gate), turn, force: false)], turn);
        }
    }

    /// <summary>Guarda la pausa nueva; si cambia lo que puede hacer, devuelve su puerta (y si tiene que parar, lo corta).</summary>
    private TargetGate? Set(TargetId id, PauseRules after, Turn turn, bool force)
    {
        if (targets.Find(id) is not { } target)
        {
            return null;
        }

        var before = target.Gate;
        target.Gate = after;
        if (!force && before.CanStartFile == after.CanStartFile && before.MustStop == after.MustStop && before.MustHold == after.MustHold)
        {
            return null;
        }

        if (after.MustStop && (force || !before.MustStop))
        {
            turn.Run(new StopTarget(id));
        }

        if (after.MustHold != before.MustHold || (force && after.MustHold))
        {
            turn.Run(new HoldTarget(id, after.MustHold));
        }

        return new TargetGate(id, after.CanStartFile, after.MustStop || after.MustHold);
    }

    private static void Publish(IReadOnlyList<TargetGate?> gates, Turn turn)
    {
        List<TargetGate> changed = [.. gates.OfType<TargetGate>()];
        if (changed.Count > 0)
        {
            turn.Publish(new TargetGatesChanged(changed));
        }
    }
}
