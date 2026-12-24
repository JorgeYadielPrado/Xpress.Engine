using Xpress.Engine.Devices;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Cómo se llama un dispositivo.</summary>
internal sealed class DeviceNames(ServerTexts texts)
{
    /// <summary>«DATOS (D:)» en una letra de Windows, «Disco local (D:)» si no tiene etiqueta; en los demás, su etiqueta o su carpeta.</summary>
    public string Of(DeviceInfo device)
    {
        if (device.IsSystem && !IsLetter(device.Root))
        {
            return texts.Text(OperatingSystem.IsMacOS() ? "ThisMac" : "ThisComputer");
        }

        var label = string.IsNullOrWhiteSpace(device.Label) ? null : device.Label.Trim();
        var generic = texts.Text(device.Kind == DeviceKind.Network ? "NetworkDrive" : "LocalDisk");
        if (IsLetter(device.Root))
        {
            return $"{label ?? generic} ({device.Root.TrimEnd('\\')})";
        }

        return label ?? (Path.GetFileName(Path.TrimEndingDirectorySeparator(device.Root)) is { Length: > 0 } folder ? folder : $"{generic} ({device.Root})");
    }

    /// <summary>El de una carpeta que no es un dispositivo: con la de encima, que hay muchas con el mismo.</summary>
    public static string OfFolder(string root)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(root);
        var name = Path.GetFileName(trimmed);
        var parent = Path.GetFileName(Path.GetDirectoryName(trimmed) ?? "");
        return name.Length == 0 ? root : parent is "" or "Volumes" ? name : $"{parent} · {name}";
    }

    private static bool IsLetter(string root) => OperatingSystem.IsWindows() && root.Length is 2 or 3 && root[1] == ':';
}
