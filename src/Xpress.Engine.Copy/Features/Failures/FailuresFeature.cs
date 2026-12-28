using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.Watchdog;

namespace Xpress.Engine.Copy.Features.Failures;

/// <summary>
/// Qué pasa cuando un intento falla. Un error definitivo falla ya. Con los demás, antes de cobrar un intento se
/// mira de quién es la culpa: del origen, si se fue (<see cref="LostSources"/>); del destino, si se desconectó, y entonces el fichero
/// espera a que vuelva sin gastar nada. Si los dos están, gasta un intento y se reintenta tras su espera
/// (<see cref="CopyOptions.RetryDelays"/>), hasta <see cref="CopyOptions.Retries"/> veces y una más al final
/// (<see cref="LastRound"/>). Un destino que no contesta se deja (<see cref="HungTargets"/>). Las esperas van por el temporizador
/// central, nunca una tarea por fichero; cancelar o cerrar mientras se espera termina al momento.
/// </summary>
internal sealed class FailuresFeature(ITargetPlaces places, EngineTimings timings)
{
    private readonly LostSources _sources = new(timings.SourceProbeEvery);
    private readonly HungTargets _targets = new();
    private readonly LastRound _last = new();

    private readonly Dictionary<JobId, (int Retries, IReadOnlyList<TimeSpan> Delays)> _policies = [];
    private readonly Dictionary<TransferId, int> _attempts = [];

    // De los que ya se avisó que esperan a que su destino acabe otra cosa.
    private readonly HashSet<TransferId> _busy = [];

    // Los que esperan su próximo intento.
    private readonly HashSet<TransferId> _retrying = [];

    // Fallos que esperan a saber si su destino sigue ahí, por destino.
    private readonly Dictionary<TargetId, List<AttemptFailed>> _inDoubt = [];

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, _) => _policies[f.Id] = (f.Options.Retries, f.Options.RetryDelays));
        routes.Fact<FixedToPlan>((f, _) => _policies[f.Id] = (f.Options.Retries, f.Options.RetryDelays));
        routes.Fact<JobEnded>((f, _) => _policies.Remove(f.Id));
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers)
            {
                _sources.Reads(queued.Transfer.Id, queued.Volume);
                _last.Opens(queued.Transfer);
            }
        });
        routes.Fact<SourceSwitched>((f, turn) =>
        {
            foreach (var switched in f.Open)
            {
                // Si esperaba a que volviera el de antes, ya no hace falta.
                var waited = _sources.Leave(switched.Transfer.Id, turn);
                _sources.Reads(switched.Transfer.Id, f.To);
                if (waited)
                {
                    turn.Publish(new RetryReady(switched.Transfer.Id));
                }
            }
        });
        routes.Fact<AttemptFailed>(OnFailed);
        routes.Fact<SourceWanted>((f, turn) => _sources.Want(f.Volume, f.IsWanted, turn));
        routes.Command<ProbeSourceDue>((c, turn) => _sources.ProbeAgain(c.Volume, turn));
        routes.Command<SourceProbed>((c, turn) =>
        {
            foreach (var fact in _sources.Probed(c, turn))
            {
                if (c.Responds)
                {
                    Doubt(fact, turn);
                }
                else
                {
                    Count(fact with { Code = ReasonCode.SourceDisconnected, Detail = null }, turn);
                }
            }
        });
        routes.Fact<DeviceCheckDone>(OnDeviceChecked);
        routes.Fact<TargetWentOffline>((f, turn) =>
        {
            // Lo que esperaba la vigilancia de ese destino ya lo sabe: espera a que vuelva.
            if (_inDoubt.Remove(f.Target, out var held))
            {
                foreach (var fact in held)
                {
                    WaitForDevice(fact, turn);
                }
            }
        });
        routes.Fact<TargetCameBack>((f, _) => _targets.Works(f.Target));
        routes.Command<LateAnswer>((c, turn) =>
        {
            if (_targets.Works(c.Target))
            {
                turn.Publish(new TargetAnswers(c.Target));
            }
        });
        routes.Command<RetryDue>((c, turn) =>
        {
            _retrying.Remove(c.Id);
            if (_attempts.ContainsKey(c.Id) || _busy.Contains(c.Id))
            {
                turn.Publish(new RetryReady(c.Id));
            }
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var volume in _sources.Away)
            {
                f.Draft.Reader(volume).IsAway = true;
            }
        });
        routes.Fact<TakingStock>((f, _) =>
        {
            foreach (var id in _retrying.Concat(_sources.Held).Concat(_last.Aside))
            {
                f.Stock.Waits(id);
            }

            foreach (var fact in _inDoubt.Values.SelectMany(h => h))
            {
                f.Stock.Waits(fact.Transfer.Id);
            }
        });
    }

    private void OnFailed(AttemptFailed fact, Turn turn)
    {
        if (!places.IsConnected(fact.Transfer.TargetId))
        {
            WaitForDevice(fact, turn);   // se fue: su error, sea el que sea, no es del fichero
        }
        else if (fact.Switched)
        {
            turn.Publish(new RetryReady(fact.Transfer.Id));   // falló el disco de antes: del nuevo, sin gastar un intento
        }
        else if (fact.Permanent)
        {
            Count(fact, turn);
        }
        else if (fact.Device == FaultKind.Busy)
        {
            WaitForTurn(fact.Transfer, turn);
        }
        else if (fact.Device == FaultKind.Gone)
        {
            turn.Publish(new DeviceGone(fact.Transfer.TargetId));
            WaitForDevice(fact, turn);
        }
        // Un disco que se saca puede dar cualquier error: siempre se mira el origen, y si está, el destino.
        else if (fact.Code == ReasonCode.TargetDisconnected || !_sources.Check(fact, turn))
        {
            Doubt(fact, turn);
        }
    }

    /// <summary>Espera a saber si su destino sigue ahí (una vigilancia por destino aunque fallen muchos).</summary>
    private void Doubt(AttemptFailed fact, Turn turn)
    {
        var target = fact.Transfer.TargetId;
        if (!_inDoubt.TryGetValue(target, out var held))
        {
            _inDoubt[target] = held = [];
            turn.Publish(new DeviceInDoubt(target));
        }
        held.Add(fact);
    }

    /// <summary>
    /// Se desconectó: vuelve a la cola sin gastar nada (su destino no empieza hasta que vuelva). Sigue ahí:
    /// el fallo no era de nadie que se fue, y cuenta el intento.
    /// </summary>
    private void OnDeviceChecked(DeviceCheckDone done, Turn turn)
    {
        if (!_inDoubt.Remove(done.Target, out var held))
        {
            return;
        }

        foreach (var fact in held)
        {
            if (!done.Responds)
            {
                WaitForDevice(fact, turn);
            }
            else
            {
                Count(fact, turn);
            }
        }
    }

    /// <summary>Vuelve a la cola sin gastar nada; su destino no empieza hasta que vuelva (el aviso sale al reencolarse).</summary>
    private static void WaitForDevice(AttemptFailed fact, Turn turn) => turn.Publish(new RetryReady(fact.Transfer.Id));

    private void WaitForTurn(TransferInfo info, Turn turn)
    {
        if (_busy.Add(info.Id))
        {
            turn.Publish(new WaitingForTurn(info));
        }

        _retrying.Add(info.Id);
        turn.After(timings.BusyPause, new RetryDue(info.Id), new RetryKey(info.Id));
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var info = fact.Transfer;
        if (fact.Ending == Ending.Completed)
        {
            _targets.Works(info.TargetId);
        }

        _retrying.Remove(info.Id);
        if (_attempts.Remove(info.Id) | _busy.Remove(info.Id))
        {
            turn.CancelTimer(new RetryKey(info.Id));
        }

        if (_inDoubt.TryGetValue(info.TargetId, out var doubted))
        {
            doubted.RemoveAll(f => f.Transfer.Id == info.Id);
        }

        _sources.Leave(info.Id, turn);
        _last.Ends(info);
        StartLastRound(info, turn);
    }

    /// <summary>Un fallo que gasta un intento: falla si era definitivo o no quedan; si no, se reintenta tras su espera.</summary>
    private void Count(AttemptFailed fact, Turn turn)
    {
        var info = fact.Transfer;
        var (retries, delays) = _policies.GetValueOrDefault(info.JobId, (0, []));
        var attempt = _attempts.GetValueOrDefault(info.Id) + 1;
        // El destino; un origen que no contesta no es culpa suya.
        var hung = fact is { Code: ReasonCode.Stalled, Network: false } && _targets.Hangs(info);
        if (fact.Permanent || hung || (attempt > retries && (retries == 0 || !_last.SetAside(info))))
        {
            turn.Publish(new GaveUp(info.Id, fact.Code, fact.Detail, fact.Permanent));
            if (hung)
            {
                turn.Publish(new TargetHung(info.TargetId));
            }

            return;
        }
        _attempts[info.Id] = attempt;
        turn.Publish(new Retrying(info, attempt, fact.Code, fact.Detail));
        if (attempt > retries)
        {
            StartLastRound(info, turn);
            return;
        }
        var delay = delays.Count == 0 ? TimeSpan.Zero : delays[Math.Min(attempt, delays.Count) - 1];
        if (delay <= TimeSpan.Zero)
        {
            turn.Publish(new RetryReady(info.Id));
        }
        else
        {
            _retrying.Add(info.Id);
            turn.After(delay, new RetryDue(info.Id), new RetryKey(info.Id));
        }
    }

    /// <summary>Si a su destino no le queda otra cosa de esa tirada, los apartados se intentan una vez más.</summary>
    private void StartLastRound(TransferInfo info, Turn turn)
    {
        foreach (var id in _last.TakeIfDone(info))
        {
            turn.Publish(new RetryReady(id));
        }
    }

    /// <summary>La clave de la espera de un reintento en el temporizador central.</summary>
    private readonly record struct RetryKey(TransferId Id);
}
