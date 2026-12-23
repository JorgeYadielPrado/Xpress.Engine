using System.Diagnostics;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared;

/// <summary>Lo que se le pide al escritorio de este equipo.</summary>
internal static class Desktop
{
    /// <summary>Abre un fichero con su aplicación, una carpeta en el Finder o el Explorador, o una página en el navegador.</summary>
    public static void Open(string what) => Start(OperatingSystem.IsWindows() ? new ProcessStartInfo(what) { UseShellExecute = true }
        : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [what]));

    /// <summary>Lo enseña señalado en su carpeta. En Linux solo se abre la carpeta: no hay una forma común de señalarlo.</summary>
    public static void Reveal(string path) => Start(
        OperatingSystem.IsWindows() ? new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")   // entrecomillado entero, el Explorador no lo entiende
        : OperatingSystem.IsMacOS() ? new ProcessStartInfo("open", ["-R", path])
        : new ProcessStartInfo("xdg-open", [Path.GetDirectoryName(path) ?? path]));

    private static void Start(ProcessStartInfo start) => Process.Start(start)?.Dispose();
}
