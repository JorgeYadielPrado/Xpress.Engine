using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <summary>En qué tipos de dispositivo se escribe sin la caché del sistema.</summary>
internal sealed record UnbufferedSettings(bool Internal = true, bool Network = true, bool External = false, bool Memories = false)
{
    public bool On(DeviceKind kind) => kind switch
    {
        DeviceKind.Boot or DeviceKind.Internal => Internal,
        DeviceKind.Network => Network,
        DeviceKind.External => External,
        _ => Memories,
    };
}
