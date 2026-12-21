namespace Xpress.Engine.Copy.Next;

/// <summary>
/// En qué volumen está una ruta: <c>D:\</c>, <c>\\servidor\recurso\</c> o el punto de montaje en macOS
/// y Linux. Es información del sistema de ficheros, no del dispositivo.
/// </summary>
internal interface IVolumes
{
    /// <summary>La raíz del volumen de una ruta completa.</summary>
    string RootOf(string fullPath);
}

/// <summary>Los volúmenes del sistema. En Unix, el punto de montaje más largo que contiene la ruta.</summary>
internal sealed class SystemVolumes : IVolumes
{
    public static SystemVolumes Instance { get; } = new();

    private SystemVolumes()
    {
    }

    public string RootOf(string fullPath)
    {
        if (OperatingSystem.IsWindows()) return Path.GetPathRoot(fullPath) ?? fullPath;
        foreach (var mount in Mounts())
        {
            var root = Path.TrimEndingDirectorySeparator(mount);
            if (mount == "/" || fullPath.Equals(root, StringComparison.Ordinal)
                || fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return mount;
        }
        return "/";
    }

    private static IEnumerable<string> Mounts()
    {
        try
        {
            return DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName).Distinct(StringComparer.Ordinal)
                .OrderByDescending(m => m.Length).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ["/"];
        }
    }
}
