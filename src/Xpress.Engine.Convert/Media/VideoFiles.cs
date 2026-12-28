namespace Xpress.Engine.Convert.Media;

/// <summary>Lo que se puede convertir de unas rutas, sueltas o dentro de las carpetas: solo vídeo y sonido.</summary>
internal static class VideoFiles
{
    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".avi", ".mpg", ".mpeg", ".mov", ".m4v", ".wmv", ".ts", ".m2ts", ".mts", ".vob", ".webm", ".flv", ".3gp", ".rmvb", ".rm", ".divx", ".ogv", ".asf", ".xvid", ".dat",
        ".mp3", ".m4a", ".flac", ".wav", ".ogg", ".opus", ".wma", ".aac", ".ac3", ".mka", ".mp2", ".mp1", ".dts", ".thd", ".ape", ".alac", ".aiff", ".aif", ".aifc",
        ".au", ".pcm", ".ra",
    };

    private static readonly EnumerationOptions _deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

    /// <param name="folders">Solo lo que lleve alguno de estos nombres en su ruta; sin ninguno, todo.</param>
    /// <param name="most">Más no se miran.</param>
    public static FoundFiles Find(IEnumerable<string> paths, IReadOnlyList<string>? folders, int most, CancellationToken cancel)
    {
        var wanted = new WantedFolders(folders);
        var found = new List<FoundFile>();
        foreach (var file in paths.SelectMany(FilesIn).Where(one => wanted.Has(one.Path)).DistinctBy(one => one.Path))
        {
            cancel.ThrowIfCancellationRequested();
            if (found.Count == most)
            {
                return new FoundFiles(found, IsCut: true);
            }

            found.Add(file);
        }

        return new FoundFiles(found, IsCut: false);
    }

    private static IEnumerable<FoundFile> FilesIn(string path)
    {
        var file = new FileInfo(path);
        if (file.Exists)
        {
            return IsMedia(file) ? [new FoundFile(path, file.Name, file.Length)] : [];
        }

        var folder = new DirectoryInfo(path);
        if (!folder.Exists)
        {
            return [];
        }

        var above = folder.Parent?.FullName ?? folder.FullName;
        return folder.EnumerateFiles("*", _deep)
            .Where(IsMedia)
            .OrderBy(one => one.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(one => new FoundFile(one.FullName, Path.GetRelativePath(above, one.FullName), one.Length));
    }

    private static bool IsMedia(FileInfo file) => _extensions.Contains(file.Extension) && !file.Name.StartsWith('.');
}

/// <param name="IsCut">Había más.</param>
internal sealed record FoundFiles(IReadOnlyList<FoundFile> Files, bool IsCut);

/// <param name="Relative">Desde la carpeta que se pidió, con ella incluida: para repetir su árbol en otro sitio.</param>
internal sealed record FoundFile(string Path, string Relative, long Length);
