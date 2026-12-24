namespace Xpress.Engine.Convert.Tools;

/// <summary>Dónde están FFmpeg y ffprobe: en la carpeta dicha; si no, en la que va con el programa; si no, los del sistema.</summary>
internal static class ToolFinder
{
    /// <summary>Donde los deja un instalador de macOS: una app abierta con doble clic no hereda la ruta de la consola.</summary>
    private static readonly string[] _usualFolders = OperatingSystem.IsWindows() ? [] : ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"];

    /// <returns>Su ruta, o null si no está.</returns>
    public static string? Find(Tool tool, string? folder)
    {
        var name = tool.ToString().ToLowerInvariant() + (OperatingSystem.IsWindows() ? ".exe" : "");
        IEnumerable<string> folders = folder is not null
            ? [folder]
            : [Path.Combine(AppContext.BaseDirectory, "ffmpeg"), AppContext.BaseDirectory, .. FromSystem(), .. _usualFolders];
        return folders.Select(one => Path.Combine(one, name)).FirstOrDefault(File.Exists);
    }

    private static string[] FromSystem() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
