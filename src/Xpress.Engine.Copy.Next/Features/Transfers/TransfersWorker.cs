using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Transfers;

/// <summary>Mira el origen antes de un reintento (<see cref="LookAtSource"/>), fuera del coordinador.</summary>
internal sealed class TransfersWorker(IInbox inbox, BackgroundWork work)
{
    public void Register(Routes routes) => routes.Effect<LookAtSource>(look => work.Track(LookAsync(look)));

    private async Task LookAsync(LookAtSource look)
    {
        await Task.Yield();   // fuera del hilo del coordinador
        long? length;
        try
        {
            var file = new FileInfo(look.Path);
            length = file.Exists ? file.Length : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            length = null;   // no se puede ni mirar: cuenta como que no está
        }
        inbox.Post(new SourceLooked(look.Id, length));
    }
}
