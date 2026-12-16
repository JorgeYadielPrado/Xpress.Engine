using System.Diagnostics;

namespace Xpress.Engine.Host.Services;

/// <summary>Lo que se pide al sistema de escritorio: abrir ficheros y mostrar carpetas (cosa del cliente, no del engine).</summary>
internal sealed class DesktopShell
{
    /// <summary>Abre un fichero con la aplicación que tenga asociada el sistema, o una URL en el navegador.</summary>
    public void Launch(string file)
    {
        var start = OperatingSystem.IsWindows() ? new ProcessStartInfo(file) { UseShellExecute = true }
            : new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { file }, UseShellExecute = false };
        Process.Start(start)?.Dispose();
    }

    /// <summary>Abre una carpeta en el Finder / Explorador, o muestra un fichero señalado en la suya.</summary>
    public void Reveal(string path)
    {
        var file = File.Exists(path);
        var start = OperatingSystem.IsWindows() ? new ProcessStartInfo("explorer.exe")
            : OperatingSystem.IsMacOS() ? new ProcessStartInfo("open")
            : new ProcessStartInfo("xdg-open");
        start.UseShellExecute = false;
        if (file && OperatingSystem.IsWindows()) start.Arguments = WindowsSelect(path);
        else if (file && OperatingSystem.IsMacOS()) { start.ArgumentList.Add("-R"); start.ArgumentList.Add(path); }
        else start.ArgumentList.Add(file ? Path.GetDirectoryName(path)! : path);
        Process.Start(start)?.Dispose();
    }

    /// <summary>
    /// Los argumentos de <c>explorer.exe</c> para señalar un fichero: <c>/select,"C:\…\fichero"</c>.
    /// Con <c>ArgumentList</c>, una ruta con espacios («Xpress Engine») salía entrecomillada entera
    /// (<c>"/select,C:\…"</c>), el Explorador no la entendía y abría Documentos.
    /// </summary>
    internal static string WindowsSelect(string path) => $"/select,\"{path}\"";
}
