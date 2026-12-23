using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>El auto-enganche: cada dispositivo que aparece se activa como destino y cada uno que vuelve se reengancha a su sesión.</summary>
public static class AutoAttachExtensions
{
    /// <summary>Empieza a enganchar con la política de la app (cuáles, con qué configuración).</summary>
    /// <param name="engine">El motor que recibe los destinos.</param>
    /// <param name="policy">Qué dispositivos hay y cómo se activan.</param>
    /// <param name="configure">Para suscribirse a los eventos del enganche antes de la primera revisión.</param>
    /// <param name="interval">Cada cuánto se revisa (por defecto <see cref="DeviceAttacher{TDevice}.DefaultInterval"/>).</param>
    /// <param name="stopping">Para la revisión también al cancelarse (el cierre de la app); igualmente hay que cerrar lo devuelto.</param>
    public static AutoAttachment<TDevice> AutoAttach<TDevice>(this ICopyEngine engine, IAttachPolicy<TDevice> policy,
        Action<DeviceAttacher<TDevice>>? configure = null, TimeSpan? interval = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(policy);
        var attacher = new DeviceAttacher<TDevice>(engine, policy);
        configure?.Invoke(attacher);
        return new AutoAttachment<TDevice>(attacher, interval, stopping);
    }
}
