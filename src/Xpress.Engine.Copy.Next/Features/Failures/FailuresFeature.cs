using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>
/// Qué pasa cuando un intento falla (plan §3.3, «Failures»): un error definitivo falla ya; los demás se
/// reintentan tras su espera (<see cref="CopyOptions.RetryDelays"/>) hasta <see cref="CopyOptions.Retries"/>
/// veces. Las esperas van por el temporizador central, nunca una tarea por fichero; cancelar o cerrar
/// mientras se espera termina al momento.
/// </summary>
internal sealed class FailuresFeature
{
    private readonly Dictionary<JobId, (int Retries, IReadOnlyList<TimeSpan> Delays)> _policies = [];
    private readonly Dictionary<TransferId, int> _attempts = [];

    public void Register(Routes routes)
    {
        routes.Fact<PathsToPlan>((f, _) => _policies[f.Id] = (f.Options.Retries, f.Options.RetryDelays));
        routes.Fact<JobEnded>((f, _) => _policies.Remove(f.Id));
        routes.Fact<AttemptFailed>(OnFailed);
        routes.Command<RetryDue>((c, turn) =>
        {
            if (_attempts.ContainsKey(c.Id)) turn.Publish(new RetryReady(c.Id));
        });
        routes.Fact<TransferEnded>((f, turn) =>
        {
            if (_attempts.Remove(f.Transfer.Id)) turn.CancelTimer(new RetryKey(f.Transfer.Id));
        });
    }

    private void OnFailed(AttemptFailed fact, Turn turn)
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
}
