namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Dónde queda en el destino cada fichero de lo tirado: la tabla del Copier, modo a modo. Puro: solo
/// opera con rutas.
/// </summary>
internal static class StructureRules
{
    /// <param name="structure">El modo del destino.</param>
    /// <param name="onlyFiles">Clic derecho «solo ficheros».</param>
    /// <param name="volumeRoot">La raíz del volumen de origen.</param>
    /// <param name="thrown">Lo tirado (ruta completa).</param>
    /// <param name="thrownIsFolder">Si lo tirado es una carpeta.</param>
    /// <param name="file">El fichero (ruta completa, dentro de lo tirado o lo tirado mismo).</param>
    /// <returns>La ruta relativa dentro del destino.</returns>
    public static string Relative(Structure structure, bool onlyFiles, string volumeRoot, string thrown, bool thrownIsFolder, string file) =>
        Path.Combine(structure.Base, Inside(structure, onlyFiles, volumeRoot, thrown, thrownIsFolder, file));

    private static string Inside(Structure structure, bool onlyFiles, string volumeRoot, string thrown, bool thrownIsFolder, string file)
    {
        var name = Path.GetFileName(file);
        var root = Path.TrimEndingDirectorySeparator(volumeRoot);
        if (structure.Mode == StructureMode.CustomFolder)
        {
            var inner = onlyFiles ? name : Below(Up(Container(thrown, thrownIsFolder), 1, root), file);
            return Path.Combine(structure.CustomFolder ?? "", inner);
        }
        if (onlyFiles || structure.Mode == StructureMode.OnlyFiles) return name;

        var from = structure.Mode switch
        {
            StructureMode.Preserve => root,
            StructureMode.KeepFolder => Up(Container(thrown, thrownIsFolder), 1, root),
            StructureMode.TopFolder => Up(Container(thrown, thrownIsFolder), 2, root),
            _ => Up(thrown, 1, root),   // NoStructure: lo tirado, sin lo de encima
        };
        return Below(from, file);
    }

    /// <summary>La carpeta de lo tirado: ella misma, o la que contiene el fichero tirado.</summary>
    private static string Container(string thrown, bool thrownIsFolder) =>
        thrownIsFolder ? Path.TrimEndingDirectorySeparator(thrown) : Path.GetDirectoryName(thrown) ?? thrown;

    /// <summary>Sube <paramref name="levels"/> carpetas sin pasar de la raíz del volumen.</summary>
    private static string Up(string path, int levels, string root)
    {
        var current = Path.TrimEndingDirectorySeparator(path);
        for (var i = 0; i < levels; i++)
        {
            if (!IsBelow(current, root)) return root;
            current = Path.GetDirectoryName(current) ?? root;
        }
        return IsBelow(current, root) || string.Equals(current, root, Paths.Comparison) ? current : root;
    }

    private static bool IsBelow(string path, string root) =>
        path.Length > root.Length && path.StartsWith(root, Paths.Comparison)
        && (root.EndsWith(Path.DirectorySeparatorChar) || path[root.Length] == Path.DirectorySeparatorChar);

    private static string Below(string folder, string file) => Path.GetRelativePath(folder, file);
}
