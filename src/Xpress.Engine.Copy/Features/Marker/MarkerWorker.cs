using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Marker;

/// <summary>Escribe la marca de un destino, con plazo y contestando siempre.</summary>
internal sealed class MarkerWorker(ProbeKit kit, IDevices devices, TimeSpan patience)
{
    /// <summary>
    /// Windows no deja cambiar un fichero mientras alguien lo lee, aunque sea un instante: el antivirus, o quien mira la nota.
    /// </summary>
    private const int _tries = 5;
    private static readonly TimeSpan _wait = TimeSpan.FromMilliseconds(100);

    public void Register(Routes routes) => routes.Effect<WriteMarker>(write => kit.Work.Track(WriteAsync(write)));

    private async Task WriteAsync(WriteMarker write)
    {
        for (var left = _tries; ; left--)
        {
            // No es mirar: se asegura en el aparato, y uno lento tarda. Sin marca no se le reconocería.
            var (answered, written) = await kit.TryAsync(() => TryWrite(write), patience).ConfigureAwait(false);
            if (written || !answered || left == 1)
            {
                kit.Inbox.Post(new MarkerWritten(write, answered && written));
                return;
            }

            await Task.Delay(_wait, kit.Time).ConfigureAwait(false);
        }
    }

    private bool TryWrite(WriteMarker write)
    {
        try
        {
            devices.At(write.Root).Marker.Write(write.Root, write.Session, write.Alias, write.Note);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
