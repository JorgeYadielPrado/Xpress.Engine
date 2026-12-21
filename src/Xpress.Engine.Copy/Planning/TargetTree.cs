namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Lo que Diferencias, Espejo y Sincronizar necesitan del destino: recorrer el alcance, mirar el tamaño
/// y la fecha, mover, borrar y quitar las carpetas vacías. Rutas completas (raíz + ruta relativa),
/// también en un destino que no es una carpeta de este equipo. Fuera del candado.
/// </summary>
internal interface ITargetTree
{
    /// <summary>Sabe mover a otra carpeta. Un driver solo renombra dentro de la misma: entonces no se mueve, se copia.</summary>
    bool CanMove { get; }

    /// <summary>Los ficheros del alcance y lo de dentro, sin ocultos ni de sistema. Vacío si no existe.</summary>
    IEnumerable<(string Path, long Length, DateTime Written)> Files(string scope);

    /// <summary>Tamaño y fecha de cada ruta, null si no existe.</summary>
    IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths);

    void Move(string from, string to);

    void Delete(string path);

    /// <summary>Quita las carpetas vacías de dentro del alcance (el alcance se queda). Lo que no se puede, se queda.</summary>
    void RemoveEmptyFolders(string scope);
}

/// <summary>Un destino que es una carpeta de este equipo.</summary>
internal sealed class FolderTree : ITargetTree
{
    public static readonly FolderTree Instance = new();

    // En el destino tampoco se miran ocultos ni de sistema: lo que no se copia nunca se borra.
    private static readonly EnumerationOptions Enumeration = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        // Tampoco los enlaces: seguirlos saldría del alcance y se borraría lo que hay fuera de él.
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
    };

    private static bool IsLink(string folder) => new DirectoryInfo(folder) is { Exists: true } d && d.Attributes.HasFlag(FileAttributes.ReparsePoint);

    public bool CanMove => true;

    public IEnumerable<(string Path, long Length, DateTime Written)> Files(string scope)
    {
        if (!Directory.Exists(scope) || IsLink(scope)) yield break;
        foreach (var path in Directory.EnumerateFiles(scope, "*", Enumeration))
        {
            FileInfo info;
            try
            {
                info = new FileInfo(path);
                if (!info.Exists) continue;
            }
            catch (IOException) { continue; }
            yield return (path, info.Length, info.LastWriteTimeUtc);
        }
    }

    public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) =>
        [.. paths.Select(p => new FileInfo(p) is { Exists: true } info ? new TargetFileStat(info.Length, info.LastWriteTimeUtc) : (TargetFileStat?)null)];

    public void Move(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: false);
    }

    public void Delete(string path)
    {
        var info = new FileInfo(path);
        if (info.Exists && info.IsReadOnly) info.IsReadOnly = false;
        File.Delete(path);
    }

    public void RemoveEmptyFolders(string scope)
    {
        if (!Directory.Exists(scope) || IsLink(scope)) return;
        try
        {
            var folders = Directory.EnumerateDirectories(scope, "*", Enumeration)
                .OrderByDescending(d => d.Length).ToList();
            foreach (var folder in folders)
            {
                try { if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se queda: no es un fallo del fichero */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* el dispositivo se fue */ }
    }
}

/// <summary>Un destino que no es una carpeta de este equipo (teléfono, PC remoto): todo por su driver.</summary>
internal sealed class DriverTree(string root, ITargetDriver driver, ITargetBrowser browser) : ITargetTree
{
    private readonly string _root = TargetPaths.Root(root);

    public bool CanMove => false;

    private string Rel(string full) => TargetPaths.Relative(_root, full).Replace(Path.DirectorySeparatorChar, '/') is var r && r == "." ? "" : r;

    private string Full(string driverPath) =>
        Path.Combine([_root, .. driverPath.Split('/', StringSplitOptions.RemoveEmptyEntries)]);

    public IEnumerable<(string Path, long Length, DateTime Written)> Files(string scope) =>
        (browser.List(Rel(scope), recursive: true, hidden: false) ?? [])
            .Where(e => !e.IsFolder)
            .Select(e => (Full(e.Path), e.Length, e.LastWriteUtc));

    public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths) => driver.Stat([.. paths.Select(Rel)]);

    public void Move(string from, string to) =>
        throw new NotSupportedException();   // CanMove es false: nunca se llama

    public void Delete(string path) => browser.Delete(Rel(path));

    public void RemoveEmptyFolders(string scope)
    {
        try
        {
            var folders = (browser.List(Rel(scope), recursive: true, hidden: true) ?? [])
                .Where(e => e.IsFolder).Select(e => e.Path)
                .OrderByDescending(p => p.Count(c => c == '/')).ThenByDescending(p => p.Length).ToList();
            foreach (var folder in folders)
            {
                try
                {
                    if (browser.List(folder, recursive: false, hidden: true) is []) browser.Delete(folder);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* se queda: no es un fallo del fichero */ }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* el dispositivo se fue */ }
    }
}
