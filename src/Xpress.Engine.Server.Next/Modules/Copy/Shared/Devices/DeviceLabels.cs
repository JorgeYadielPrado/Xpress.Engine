using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>Lo que se anota de un dispositivo en su destino: sigue con él aunque lo desconecten, y va al historial.</summary>
internal static class DeviceLabels
{
    public static IReadOnlyDictionary<string, string> Of(Device device) =>
        new Dictionary<string, string> { ["name"] = device.Alias ?? device.Name, ["kind"] = device.Kind.ToString() };

    /// <summary>El nombre para enseñar; sin él, el de su carpeta.</summary>
    public static string NameIn(IReadOnlyDictionary<string, string>? labels, string root) => labels?.GetValueOrDefault("name") ?? DeviceNames.OfFolder(root);

    /// <summary>Null: es una carpeta que se añadió a mano.</summary>
    public static DeviceKind? KindIn(IReadOnlyDictionary<string, string>? labels) =>
        Enum.TryParse<DeviceKind>(labels?.GetValueOrDefault("kind"), out var kind) ? kind : null;
}
