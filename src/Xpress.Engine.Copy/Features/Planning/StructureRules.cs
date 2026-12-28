namespace Xpress.Engine.Copy.Features.Planning;

/// <summary>
/// Dónde queda en el destino cada fichero de lo tirado: modo a modo. Puro: solo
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
    public static string Relative(Structure structure, bool onlyFiles, string volumeRoot, string thrown, bool thrownIsFolder, string file)
    {
        // Las de un celular, como si su raíz fuera la de un disco.
        string Local(string path) => DevicePath.IsAddress(volumeRoot) ? Path.DirectorySeparatorChar + DevicePath.Relative(volumeRoot, path) : path;
        return Path.Combine(structure.Base, Inside(structure, onlyFiles, Local(volumeRoot), Local(thrown), thrownIsFolder, Local(file)));
    }

    private static string Inside(Structure structure, bool onlyFiles, string volumeRoot, string thrown, bool thrownIsFolder, string file)
    {
        var name = Path.GetFileName(file);
        var root = Path.TrimEndingDirectorySeparator(volumeRoot);
        if (structure.Mode == StructureMode.CustomFolder)
        {
            var inner = onlyFiles ? name : Below(Up(Container(thrown, thrownIsFolder), 1, root), file);
            return Path.Combine(structure.CustomFolder ?? "", inner);
        }
        if (onlyFiles || structure.Mode == StructureMode.OnlyFiles)
        {
            return name;
        }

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
            if (!Paths.IsUnder(root, current))
            {
                return root;
            }

            current = Path.GetDirectoryName(current) ?? root;
        }
        return Paths.IsUnder(root, current) || string.Equals(current, root, Paths.Comparison) ? current : root;
    }

    private static string Below(string folder, string file) => Path.GetRelativePath(folder, file);
}
