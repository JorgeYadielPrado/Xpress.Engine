namespace Xpress.Engine.Devices;

/// <summary>Lista los dispositivos montados. Cada copiador puede tener el suyo; <see cref="DeviceProvider.System"/> trae uno por sistema.</summary>
public interface IDeviceProvider
{
    /// <summary>Los volúmenes montados ahora, con su espacio libre actual.</summary>
    IReadOnlyList<DeviceInfo> List();
}
