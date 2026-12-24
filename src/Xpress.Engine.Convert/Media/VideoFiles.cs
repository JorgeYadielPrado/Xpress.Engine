namespace Xpress.Engine.Convert.Media;

/// <summary>Lo que se puede convertir de unas rutas: los ficheros, y lo que hay dentro de las carpetas.</summary>
internal static class VideoFiles
{
    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".avi", ".mpg", ".mpeg", ".mov", ".m4v", ".wmv", ".ts", ".m2ts", ".mts", ".vob", ".webm", ".flv", ".3gp", ".rmvb", ".rm", ".divx", ".ogv", ".asf",
        ".mp3", ".m4a", ".flac", ".wav", ".ogg", ".opus", ".wma", ".aac", ".ac3", ".mka",
    };

    private static readonly EnumerationOptions _deep = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

    /// <param name="most">Más no se miran.</param>
    public static FoundFiles Find(IEnumerable<string> paths, int most, CancellationToken cancel)
    {
        var found = new List<FoundFile>();
        foreach (var file in paths.SelectMany(FilesIn).DistinctBy(one => one.Path))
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
        // Lo pedido por su nombre se admite tal cual: ya se verá si es un vídeo.
        if (File.Exists(path))
        {
            return [new FoundFile(path, Path.GetFileName(path), new FileInfo(path).Length)];
        }

        var folder = new DirectoryInfo(path);
        if (!folder.Exists)
        {
            return [];
        }

        var above = folder.Parent?.FullName ?? folder.FullName;
        return folder.EnumerateFiles("*", _deep)
            .Where(file => _extensions.Contains(file.Extension) && !file.Name.StartsWith('.'))
            .OrderBy(file => file.FullName, StringComparer.OrdinalIgnoreCase)
            .Select(file => new FoundFile(file.FullName, Path.GetRelativePath(above, file.FullName), file.Length));
    }
}

/// <param name="IsCut">Había más.</param>
internal sealed record FoundFiles(IReadOnlyList<FoundFile> Files, bool IsCut);

/// <param name="Relative">Desde la carpeta que se pidió, con ella incluida: para repetir su árbol en otro sitio.</param>
internal sealed record FoundFile(string Path, string Relative, long Length);
