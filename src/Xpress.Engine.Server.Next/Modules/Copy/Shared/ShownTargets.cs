using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Qué destinos se enseñan: los mismos en la lista, en la foto y en la página de los clientes.</summary>
internal sealed class ShownTargets(SeenDevices devices)
{
    /// <summary>
    /// Uno desconectado, solo si le queda trabajo: el motor guarda su sesión y, si vuelve, sale otra vez con sus contadores.
    /// Uno oculto, solo mientras trabaja.
    /// </summary>
    public IEnumerable<TargetSnapshot> In(EngineSnapshot now) => now.Targets.Where(t =>
        (t.IsConnected || TargetStates.HasWork(t))
        && (devices.At(t.Root) is not { Visible: false } || TargetStates.StateOf(t) is TargetState.Copy or TargetState.Queued or TargetState.Paused));
}
