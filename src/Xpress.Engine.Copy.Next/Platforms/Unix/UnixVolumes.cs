namespace Xpress.Engine.Copy.Next.Platforms.Unix;

/// <summary>macOS y Linux: el volumen de una ruta es el punto de montaje más largo que la contiene.</summary>
internal static class UnixVolumes
{
    public static string RootOf(string fullPath)
    {
        foreach (var mount in Mounts())
        {
            var root = Path.TrimEndingDirectorySeparator(mount);
            if (mount == "/" || fullPath.Equals(root, StringComparison.Ordinal)
                || fullPath.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return mount;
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
