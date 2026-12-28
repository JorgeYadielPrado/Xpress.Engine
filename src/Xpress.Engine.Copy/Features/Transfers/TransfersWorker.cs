using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Transfers;

/// <summary>Mira el origen antes de un reintento (<see cref="LookAtSource"/>), fuera del coordinador.</summary>
internal sealed class TransfersWorker(IInbox inbox, BackgroundWork work, IDevices devices)
{
    public void Register(Routes routes) => routes.Effect<LookAtSource>(look => work.Track(LookAsync(look)));

    private async Task LookAsync(LookAtSource look)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        long? length;
        try
        {
            length = devices.At(look.Path).Files.Look(look.Path)?.Length;
        }
        catch (Exception e)
        {
            if (e is not (IOException or UnauthorizedAccessException))
            {
                work.Track(Task.FromException(e));   // se deja constancia
            }

            length = null;   // no se puede ni mirar: cuenta como que no está
        }
        inbox.Post(new SourceLooked(look.Id, look.Path, length, IsAway: length is null && look.Volume is { } volume && !IsThere(volume)));
    }

    private bool IsThere(string volume)
    {
        try
        {
            return devices.At(volume).Presence.RootExists(volume);
        }
        catch (Exception e)
        {
            work.Track(Task.FromException(e));
            return false;
        }
    }
}
