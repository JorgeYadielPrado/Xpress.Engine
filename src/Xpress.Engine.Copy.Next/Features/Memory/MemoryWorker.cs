using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Memory;

/// <summary>Lee la RAM libre del sistema (<see cref="ReadFreeRam"/>): una llamada al sistema, sin esperas.</summary>
internal sealed class MemoryWorker(IInbox inbox, IMemoryProbe probe)
{
    public void Register(Routes routes) => routes.Effect<ReadFreeRam>(_ => inbox.Post(new FreeRamRead(probe.AvailableRam())));
}
