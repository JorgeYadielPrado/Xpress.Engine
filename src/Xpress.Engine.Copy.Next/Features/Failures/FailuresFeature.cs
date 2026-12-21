using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>
/// Qué pasa cuando un intento falla (plan §3.3, «Failures»): un error definitivo falla ya; los demás se
/// reintentan tras su espera (<see cref="CopyOptions.RetryDelays"/>) hasta <see cref="CopyOptions.Retries"/>
/// veces. Un error de red no gasta un intento sin mirar antes si se cayó el origen: una sonda por volumen;
/// si está caído, sus ficheros esperan a que vuelva (<see cref="EngineTimings.SourceWaitLimit"/>). Las
/// esperas van por el temporizador central, nunca una tarea por fichero; cancelar o cerrar mientras se
/// espera termina al momento.
/// </summary>
internal sealed class FailuresFeature(EngineTimings timings)
{
    private readonly Dictionary<TransferId, string> _volumes = [];
    private readonly Dictionary<string, SourceWatch> _sources = new(Paths.Comparer);

    private readonly Dictionary<JobId, (int Retries, IReadOnlyList<TimeSpan> Delays)> _policies = [];
    private readonly Dictionary<TransferId, int> _attempts = [];

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, _) => _policies[f.Id] = (f.Options.Retries, f.Options.RetryDelays));
        routes.Fact<JobEnded>((f, _) => _policies.Remove(f.Id));
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) _volumes[queued.Transfer.Id] = queued.Volume;
        });
        routes.Fact<AttemptFailed>(OnFailed);
        routes.Command<SourceProbed>(OnProbed);
        routes.Command<ProbeSourceDue>((c, turn) =>
        {
            if (!_sources.TryGetValue(c.Volume, out var watch) || watch.Probing) return;
            watch.Probing = true;
            turn.Run(new ProbeSource(c.Volume));
        });
        routes.Command<RetryDue>((c, turn) =>
        {
            if (_attempts.ContainsKey(c.Id)) turn.Publish(new RetryReady(c.Id));
        });
        routes.Fact<TransferEnded>(OnEnded);
    }

    private void OnFailed(AttemptFailed fact, Turn turn)
    {
        if (fact.Network && !fact.Permanent && _volumes.TryGetValue(fact.Transfer.Id, out var volume))
        {
            if (!_sources.TryGetValue(volume, out var watch)) _sources[volume] = watch = new SourceWatch();
            watch.Held.Add(fact);
            if (watch.Down) turn.Publish(new WaitingForSource(fact.Transfer));
            else if (!watch.Probing)
            {
                watch.Probing = true;
                turn.Run(new ProbeSource(volume));
            }
            return;
        }
        Count(fact, turn);
    }

    /// <summary>
    /// Responde: si estaba caído, sus ficheros vuelven sin gastar nada; si no, el fallo no era del origen y
    /// cuenta como intento. No responde: esperan, y se vuelve a mirar dentro de un rato, hasta el límite.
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
                if (probed.Responds && watch.Down) turn.Publish(new RetryReady(fact.Transfer.Id));
                else Count(fact, turn);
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
        if (_attempts.Remove(id)) turn.CancelTimer(new RetryKey(id));
        if (!_volumes.Remove(id, out var volume) || !_sources.TryGetValue(volume, out var watch)) return;
        watch.Held.RemoveAll(f => f.Transfer.Id == id);
        if (watch.Held.Count > 0 || watch.Probing) return;
        _sources.Remove(volume);   // nadie espera ya a este origen
        turn.CancelTimer(new ProbeKey(volume));
    }

    /// <summary>Un fallo que gasta un intento: falla si era definitivo o no quedan; si no, se reintenta tras su espera.</summary>
    private void Count(AttemptFailed fact, Turn turn)
    {
        var info = fact.Transfer;
        var (retries, delays) = _policies.GetValueOrDefault(info.JobId, (0, []));
        var attempt = _attempts.GetValueOrDefault(info.Id) + 1;
        if (fact.Permanent || attempt > retries)
        {
            turn.Publish(new GaveUp(info.Id, fact.Code, fact.Detail));
            return;
        }
        _attempts[info.Id] = attempt;
        turn.Publish(new Retrying(info, attempt, fact.Code, fact.Detail));
        var delay = delays.Count == 0 ? TimeSpan.Zero : delays[Math.Min(attempt, delays.Count) - 1];
        if (delay <= TimeSpan.Zero) turn.Publish(new RetryReady(info.Id));
        else turn.After(delay, new RetryDue(info.Id), new RetryKey(info.Id));
    }

    /// <summary>La clave de la espera de un reintento en el temporizador central.</summary>
    private readonly record struct RetryKey(TransferId Id);

    /// <summary>La clave de la próxima sonda de un origen caído.</summary>
    private readonly record struct ProbeKey(string Volume);
}
