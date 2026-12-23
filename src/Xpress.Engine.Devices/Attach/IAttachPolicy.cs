using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// Lo que decide la app al enganchar dispositivos: cuáles hay, cuáles se activan solos y con qué
/// configuración. <typeparamref name="TDevice"/> es el dispositivo tal como lo ve la app
/// (<see cref="DeviceInfo"/> o el suyo propio, con nombre, tipo elegido a mano, visibilidad…).
/// </summary>
public interface IAttachPolicy<TDevice>
{
    /// <summary>Los dispositivos montados ahora.</summary>
    IReadOnlyList<TDevice> List();

    /// <summary>La raíz montada del dispositivo.</summary>
    string RootOf(TDevice device);

    /// <summary>¿Se activa solo como destino al aparecer?</summary>
    bool ShouldAttach(TDevice device);

    /// <summary>Lo da de alta como destino (<see cref="ICopyEngine.AddTarget(string, TargetConfig?, DeviceIdentity?)"/>) con su configuración.</summary>
    Target Attach(TDevice device);
}
