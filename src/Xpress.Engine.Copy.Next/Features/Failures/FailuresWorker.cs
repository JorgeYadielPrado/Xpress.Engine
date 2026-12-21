using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>
/// Mira si un origen responde (<see cref="ProbeSource"/>), con plazo: una sonda colgada cuenta como que no.
/// La sonda colgada se sigue vigilando en <paramref name="abandoned"/>, que cerrar el motor no espera.
/// </summary>
internal sealed class FailuresWorker(IInbox inbox, BackgroundWork work, BackgroundWork abandoned, EngineTimings timings, TimeProvider time)
{
    public void Register(Routes routes) => routes.Effect<ProbeSource>(probe => work.Track(ProbeAsync(probe.Volume)));

    private async Task ProbeAsync(string volume)
    {
        var looking = Task.Run(() => Directory.Exists(volume));
        bool responds;
        try
        {
            responds = await looking.WaitAsync(timings.ProbeTimeout, time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            abandoned.Track(looking);
            responds = false;
        }
        inbox.Post(new SourceProbed(volume, responds));
    }
}
