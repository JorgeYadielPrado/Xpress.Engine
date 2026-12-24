namespace Xpress.Engine.Devices;

/// <summary>Lista los dispositivos montados. Cada copiador puede tener el suyo; <see cref="DeviceProvider.System"/> trae uno por sistema.</summary>
internal interface IDeviceProvider
{
    /// <summary>Los volúmenes montados ahora, con su espacio libre actual.</summary>
    public IReadOnlyList<DeviceInfo> List();
}
