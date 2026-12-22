using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Memory;

/// <summary>Lee la RAM libre del sistema (<see cref="ReadFreeRam"/>): una llamada al sistema, sin esperas.</summary>
internal sealed class MemoryWorker(IInbox inbox, IMemoryProbe probe)
{
    public void Register(Routes routes) => routes.Effect<ReadFreeRam>(_ =>
    {
        long? free = null;   // si no se puede saber, se contesta igual: sin respuesta no se volvería a mirar
        try
        {
            free = probe.AvailableRam();
        }
        finally
        {
            inbox.Post(new FreeRamRead(free));
        }
    });
}
