using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Readers;

/// <summary>Mira qué tiene un ayudante de lo que va llegando (<see cref="LookInHelper"/>), fuera del coordinador.</summary>
internal sealed class ReadersWorker(ProbeKit kit, SourceFinder finder)
{
    public void Register(Routes routes) => routes.Effect<LookInHelper>(look => kit.Work.Track(LookAsync(look)));

    private async Task LookAsync(LookInHelper look)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        var found = await finder.LookAsync(look.Folders, look.Disk, look.Files).ConfigureAwait(false);
        if (found.Count > 0)
        {
            kit.Inbox.Post(new HelperLooked(look.Volume, look.Disk, found));
        }
    }
}
