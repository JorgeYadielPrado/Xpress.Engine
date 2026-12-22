using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.NoRoom;

/// <summary>Pregunta el espacio libre de unos destinos, con plazo. Contesta siempre: lo que no se sabe, null.</summary>
internal sealed class NoRoomWorker(ProbeKit kit, IDevices devices)
{
    public void Register(Routes routes) => routes.Effect<MeasureFree>(measure => kit.Work.Track(MeasureAsync(measure)));

    private async Task MeasureAsync(MeasureFree measure)
    {
        var free = await Task.WhenAll(measure.Looks.Select(async look =>
            (look, (await kit.AskAgainAsync((nameof(MeasureFree), look.Root), () => devices.At(look.Root).Presence.FreeSpace(look.Root)).ConfigureAwait(false)).Value))).ConfigureAwait(false);
        kit.Inbox.Post(new FreeMeasured(measure.Ticket, free));
    }
}
