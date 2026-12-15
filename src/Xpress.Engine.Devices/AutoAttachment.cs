using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// El auto-enganche para cualquier app .NET (consola, WPF, Avalonia…), sin ASP.NET: cada dispositivo
/// que aparece se activa como destino y cada uno que vuelve se reengancha a su sesión.
/// <code>
/// await using var engine = CopyEngine.Create();
/// await using var devices = engine.AutoAttach();   // con la política por defecto
/// </code>
/// </summary>
public static class AutoAttachExtensions
{
    /// <summary>
    /// Empieza a enganchar con <see cref="DefaultAttachPolicy"/> sobre <paramref name="provider"/>
    /// (por defecto, <see cref="DeviceProvider.Default"/>). Para dejar de hacerlo, se cierra lo devuelto.
    /// </summary>
    /// <param name="engine">El motor que recibe los destinos.</param>
    /// <param name="provider">De dónde salen los dispositivos.</param>
    /// <param name="configure">Para suscribirse a los eventos del enganche antes de la primera revisión.</param>
    /// <param name="interval">Cada cuánto se revisa (por defecto <see cref="DeviceAttacher{TDevice}.DefaultInterval"/>).</param>
    /// <param name="stopping">Para la revisión también al cancelarse (el cierre de la app); igualmente hay que cerrar lo devuelto.</param>
    public static AutoAttachment<DeviceInfo> AutoAttach(this ICopyEngine engine, IDeviceProvider? provider = null,
        Action<DeviceAttacher<DeviceInfo>>? configure = null, TimeSpan? interval = null, CancellationToken stopping = default)
    {
        ArgumentNullException.ThrowIfNull(engine);
        return engine.AutoAttach(new DefaultAttachPolicy(engine, provider ?? DeviceProvider.Default), configure, interval, stopping);
    }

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

/// <summary>
/// Un auto-enganche en marcha (<see cref="AutoAttachExtensions.AutoAttach(ICopyEngine, IDeviceProvider?, Action{DeviceAttacher{DeviceInfo}}?, TimeSpan?, CancellationToken)"/>).
/// Cerrarlo para la revisión y espera a que termine; los destinos ya enganchados se quedan.
/// </summary>
public sealed class AutoAttachment<TDevice> : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop;

    internal AutoAttachment(DeviceAttacher<TDevice> attacher, TimeSpan? interval, CancellationToken stopping)
    {
        _stop = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Attacher = attacher;
        Completion = attacher.Start(_stop.Token, interval);
    }

    /// <summary>El enganche, con sus eventos (<see cref="DeviceAttacher{TDevice}.Attached"/>…).</summary>
    public DeviceAttacher<TDevice> Attacher { get; }

    /// <summary>Termina cuando la revisión para.</summary>
    public Task Completion { get; }

    /// <summary>Para la revisión y espera a que termine.</summary>
    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        await Completion.ConfigureAwait(false);
        _stop.Dispose();
    }
}
