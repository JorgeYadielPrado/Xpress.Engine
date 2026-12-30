using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Failures;

/// <summary>Mira si un origen responde (<see cref="ProbeSource"/>), con plazo: una sonda colgada cuenta como que no.</summary>
internal sealed class FailuresWorker(ProbeKit kit, IDevices devices)
{
    public void Register(Routes routes) => routes.Effect<ProbeSource>(probe => kit.Work.Track(ProbeAsync(probe.Volume)));

    private async Task ProbeAsync(string volume)
    {
        var (answered, there) = await kit.AskAgainAsync((nameof(ProbeSource), volume), () => devices.At(volume).Presence.RootExists(volume)).ConfigureAwait(false);
        kit.Inbox.Post(new SourceProbed(volume, answered && there, devices.ComesBack(volume)));
    }
}
