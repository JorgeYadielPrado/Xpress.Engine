using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Features.Watchdog;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>
/// Qué pasa cuando un intento falla (plan §3.3, «Failures»): un error definitivo falla ya; los demás se
/// reintentan tras su espera (<see cref="CopyOptions.RetryDelays"/>) hasta <see cref="CopyOptions.Retries"/>
/// veces. Antes de cobrar un intento se mira su destino (una vigilancia por destino, no por fichero): si
/// se desconectó, el fichero espera a que vuelva sin gastar nada. Un error de red no gasta un intento sin mirar antes si se cayó el origen: una sonda por volumen;
/// si está caído, sus ficheros esperan a que vuelva (<see cref="EngineTimings.SourceWaitLimit"/>). Las
/// esperas van por el temporizador central, nunca una tarea por fichero; cancelar o cerrar mientras se
/// espera termina al momento.
/// </summary>
internal sealed class FailuresFeature(ITargetPlaces places, EngineTimings timings)
{
    private readonly Dictionary<TransferId, string> _volumes = [];
    private readonly Dictionary<string, SourceWatch> _sources = new(Paths.Comparer);

    private readonly Dictionary<JobId, (int Retries, IReadOnlyList<TimeSpan> Delays)> _policies = [];
    private readonly Dictionary<TransferId, int> _attempts = [];

    // Los que esperan su próximo intento.
    private readonly HashSet<TransferId> _retrying = [];

    /// <summary>Ficheros seguidos en los que se cuelga un destino antes de dejar de intentarlo con él.</summary>
    internal const int HangsAllowed = 3;

    // En cuáles se colgó cada destino sin que entrara ninguno entre medias, y con qué destinos se dejó de intentar.
    private readonly Dictionary<TargetId, HashSet<TransferId>> _hangs = [];
    private readonly HashSet<TargetId> _hung = [];

    // Fallos que esperan a saber si su destino sigue ahí, por destino.
    private readonly Dictionary<TargetId, List<AttemptFailed>> _inDoubt = [];

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, _) => _policies[f.Id] = (f.Options.Retries, f.Options.RetryDelays));
        routes.Fact<FixedToPlan>((f, _) => _policies[f.Id] = (f.Options.Retries, f.Options.RetryDelays));
        routes.Fact<JobEnded>((f, _) => _policies.Remove(f.Id));
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) _volumes[queued.Transfer.Id] = queued.Volume;
        });
        routes.Fact<SourceSwitched>((f, turn) =>
        {
            foreach (var switched in f.Open)
            {
                var id = switched.Transfer.Id;
                _volumes[id] = f.To;
                // Esperaba a que volviera el de antes: ya no hace falta.
                if (LeaveWatch(id, f.From, turn)) turn.Publish(new RetryReady(id));
            }
        });
        routes.Fact<AttemptFailed>(OnFailed);
        routes.Fact<DeviceCheckDone>(OnDeviceChecked);
        routes.Fact<TargetWentOffline>((f, turn) =>
        {
            // Lo que esperaba la vigilancia de ese destino ya lo sabe: espera a que vuelva.
            if (_inDoubt.Remove(f.Target, out var held)) foreach (var fact in held) WaitForDevice(fact, turn);
        });
        routes.Command<SourceProbed>(OnProbed);
        routes.Command<LateAnswer>((c, turn) =>
        {
            _hangs.Remove(c.Target);
            if (_hung.Remove(c.Target)) turn.Publish(new TargetAnswers(c.Target));
        });
        routes.Fact<TargetCameBack>((f, _) => Works(f.Target));
        routes.Fact<TakingStock>((f, _) =>
        {
            foreach (var id in _retrying) f.Stock.Waits(id);
            foreach (var fact in _inDoubt.Values.Concat(_sources.Values.Select(s => s.Held)).SelectMany(h => h)) f.Stock.Waits(fact.Transfer.Id);
        });
        routes.Command<ProbeSourceDue>((c, turn) =>
        {
            if (!_sources.TryGetValue(c.Volume, out var watch) || watch.Probing) return;
            watch.Probing = true;
            turn.Run(new ProbeSource(c.Volume));
        });
        routes.Command<RetryDue>((c, turn) =>
        {
            _retrying.Remove(c.Id);
            if (_attempts.ContainsKey(c.Id)) turn.Publish(new RetryReady(c.Id));
        });
        routes.Fact<TransferEnded>(OnEnded);
    }

    private void OnFailed(AttemptFailed fact, Turn turn)
    {
        if (!places.IsConnected(fact.Transfer.TargetId))
        {
            WaitForDevice(fact, turn);   // se fue: su error, sea el que sea, no es del fichero
            return;
        }
        if (fact.Permanent)
        {
            Count(fact, turn);
            return;
        }
        // Un error de red: primero el origen (una sonda rápida); si responde, se mira el destino.
        if (fact.Network && _volumes.TryGetValue(fact.Transfer.Id, out var volume)) WatchSource(fact, volume, turn);
        else Doubt(fact, turn);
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
        if (!_inDoubt.Remove(done.Target, out var held)) return;
        foreach (var fact in held)
        {
            if (!done.Responds) WaitForDevice(fact, turn);
            else Count(fact, turn);
        }
    }

    /// <summary>Vuelve a la cola sin gastar nada; su destino no empieza hasta que vuelva (el aviso sale al reencolarse).</summary>
    private static void WaitForDevice(AttemptFailed fact, Turn turn) => turn.Publish(new RetryReady(fact.Transfer.Id));

    private void WatchSource(AttemptFailed fact, string volume, Turn turn)
    {
        if (!_sources.TryGetValue(volume, out var watch)) _sources[volume] = watch = new SourceWatch();
        watch.Held.Add(fact);
        if (watch.Down) turn.Publish(new WaitingForSource(fact.Transfer));
        else if (!watch.Probing)
        {
            watch.Probing = true;
            turn.Run(new ProbeSource(volume));
        }
    }

    /// <summary>
    /// Responde: si estaba caído, sus ficheros vuelven sin gastar nada; si no, el fallo no era del origen y
    /// se mira el destino. Pasado el límite, cuenta como intento. No responde: esperan, y se vuelve a mirar dentro de un rato, hasta el límite.
    /// </summary>
    private void OnProbed(SourceProbed probed, Turn turn)
    {
        if (!_sources.TryGetValue(probed.Volume, out var watch)) return;
        watch.Probing = false;
        if (probed.Responds || (watch.Down && turn.Now - watch.Since >= timings.SourceWaitLimit))
        {
            _sources.Remove(probed.Volume);
            turn.CancelTimer(new ProbeKey(probed.Volume));
            foreach (var fact in watch.Held)
            {
                if (!probed.Responds) Count(fact, turn);
                else if (watch.Down) turn.Publish(new RetryReady(fact.Transfer.Id));
                else Doubt(fact, turn);
            }
            return;
        }
        if (!watch.Down)
        {
            watch.Down = true;
            watch.Since = turn.Now;
            foreach (var fact in watch.Held) turn.Publish(new WaitingForSource(fact.Transfer));
        }
        turn.After(timings.SourceProbeEvery, new ProbeSourceDue(probed.Volume), new ProbeKey(probed.Volume));
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var id = fact.Transfer.Id;
        if (fact.Ending == Ending.Completed) Works(fact.Transfer.TargetId);
        _retrying.Remove(id);
        if (_attempts.Remove(id)) turn.CancelTimer(new RetryKey(id));
        if (_inDoubt.TryGetValue(fact.Transfer.TargetId, out var doubted)) doubted.RemoveAll(f => f.Transfer.Id == id);
        if (_volumes.Remove(id, out var volume)) LeaveWatch(id, volume, turn);
    }

    /// <summary>Deja de esperar a ese origen. Contesta si lo esperaba.</summary>
    private bool LeaveWatch(TransferId id, string volume, Turn turn)
    {
        if (!_sources.TryGetValue(volume, out var watch)) return false;
        var waited = watch.Held.RemoveAll(f => f.Transfer.Id == id) > 0;
        if (watch.Held.Count > 0 || watch.Probing) return waited;
        _sources.Remove(volume);   // nadie espera ya a este origen
        turn.CancelTimer(new ProbeKey(volume));
        return waited;
    }

    /// <summary>Un fallo que gasta un intento: falla si era definitivo o no quedan; si no, se reintenta tras su espera.</summary>
    private void Count(AttemptFailed fact, Turn turn)
    {
        var info = fact.Transfer;
        var (retries, delays) = _policies.GetValueOrDefault(info.JobId, (0, []));
        var attempt = _attempts.GetValueOrDefault(info.Id) + 1;
        var hung = fact is { Code: ReasonCode.Stalled, Network: false };   // el destino; un origen que no contesta no es culpa suya
        var last = hung && IsHung(info);
        if (fact.Permanent || attempt > retries || last)
        {
            turn.Publish(new GaveUp(info.Id, fact.Code, fact.Detail, fact.Permanent));
            if (last) turn.Publish(new TargetHung(info.TargetId));
            return;
        }
        _attempts[info.Id] = attempt;
        turn.Publish(new Retrying(info, attempt, fact.Code, fact.Detail));
        var delay = delays.Count == 0 ? TimeSpan.Zero : delays[Math.Min(attempt, delays.Count) - 1];
        if (delay <= TimeSpan.Zero) turn.Publish(new RetryReady(info.Id));
        else
        {
            _retrying.Add(info.Id);
            turn.After(delay, new RetryDue(info.Id), new RetryKey(info.Id));
        }
    }

    private void Works(TargetId target)
    {
        _hangs.Remove(target);
        _hung.Remove(target);
    }

    /// <summary>
    /// Se cuelga con este fichero. Contesta si ya son demasiados seguidos (distintos: el motor no insiste con el mismo, pasa al
    /// siguiente). Lo que se le mande después tiene una oportunidad, y con uno más que se cuelgue se deja otra vez.
    /// </summary>
    private bool IsHung(TransferInfo info)
    {
        if (!_hangs.TryGetValue(info.TargetId, out var files)) _hangs[info.TargetId] = files = [];
        files.Add(info.Id);
        if (files.Count < HangsAllowed) return false;
        files.Remove(info.Id);
        _hung.Add(info.TargetId);
        return true;
    }

    /// <summary>La clave de la espera de un reintento en el temporizador central.</summary>
    private readonly record struct RetryKey(TransferId Id);

    /// <summary>La clave de la próxima sonda de un origen caído.</summary>
    private readonly record struct ProbeKey(string Volume);
}
