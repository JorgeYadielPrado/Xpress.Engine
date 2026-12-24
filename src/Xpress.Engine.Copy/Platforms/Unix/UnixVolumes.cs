namespace Xpress.Engine.Copy.Platforms.Unix;

/// <summary>
/// macOS y Linux: el volumen de una ruta es el punto de montaje más largo que la contiene. El de un disco que no está es donde se montaría:
/// si no, pasaría por ser el del sistema.
/// </summary>
internal static class UnixVolumes
{
    private static readonly string[] _mountFolders = ["/Volumes/", "/run/media/", "/media/", "/mnt/"];

    public static string RootOf(string fullPath) => Unmounted(fullPath) ?? Mounted(fullPath);

    /// <summary>La primera carpeta que falta, donde se montan los discos (<c>/Volumes/X</c>, <c>/media/ana/X</c>). Null: no falta ninguna.</summary>
    private static string? Unmounted(string fullPath)
    {
        if (_mountFolders.FirstOrDefault(f => fullPath.StartsWith(f, StringComparison.Ordinal) && fullPath.Length > f.Length) is not { } folder)
        {
            return null;
        }

        var mounted = Path.TrimEndingDirectorySeparator(Mounted(fullPath));
        if (mounted.Length >= folder.Length)
        {
            return null;   // está en un disco que sí está: lo que falte, lo borraron
        }

        for (var end = folder.Length; end < fullPath.Length;)
        {
            end = fullPath.IndexOf('/', end + 1);
            var part = end < 0 ? fullPath : fullPath[..end];
            if (!Directory.Exists(part) && !File.Exists(part))
            {
                return part;
            }

            if (end < 0)
            {
                break;
            }
        }
        return null;
    }

    private static string Mounted(string fullPath)
    {
        foreach (var mount in Mounts())
        {
            if (Paths.Comparer.Equals(Path.TrimEndingDirectorySeparator(mount), fullPath) || Paths.IsUnder(mount, fullPath))
            {
                return mount;
            }
        }
        return "/";
    }

    private static List<string> Mounts()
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
