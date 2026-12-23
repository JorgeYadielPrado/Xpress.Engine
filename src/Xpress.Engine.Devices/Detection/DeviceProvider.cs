using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Devices;

/// <summary>Los proveedores de dispositivos de serie: el del sistema actual y sus piezas.</summary>
internal static class DeviceProvider
{
    /// <summary>
    /// Los teléfonos y tabletas por MTP del sistema actual, o null donde aún no hay (solo Windows,
    /// por ahora). Ya va sumado a <see cref="System"/>; está aquí para escuchar sus avisos.
    /// </summary>
    public static MtpDeviceProvider? Phones { get; } = MtpDeviceProvider.ForSystem();

    /// <summary>El proveedor del sistema actual (Windows, macOS o Linux), con los teléfonos donde los hay.</summary>
    public static IDeviceProvider System { get; } =
        OperatingSystem.IsWindows() ? Combine(new WindowsDeviceProvider(), Phones!)
        : OperatingSystem.IsMacOS() ? new MacDeviceProvider()
        : new LinuxDeviceProvider();

    /// <summary>
    /// Une varios proveedores en uno: «los del sistema más los míos». Si dos dan el mismo
    /// dispositivo (mismo <see cref="DeviceInfo.Id"/> o misma raíz), vale el del primero. Un
    /// proveedor que falla no tumba a los demás: su lista se omite en esa vuelta.
    /// </summary>
    public static IDeviceProvider Combine(params IDeviceProvider[] providers) => new CombinedProvider(providers);
}
