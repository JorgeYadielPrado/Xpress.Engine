using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer;

/// <summary>Las rutas del explorador: siempre completas, para que dos paneles hablen de lo mismo aunque miren discos distintos.</summary>
internal static class FilePath
{
    /// <summary>La ruta como se guarda: completa y sin separador al final. Lanza si no es completa: el explorador no tiene «carpeta actual».</summary>
    public static string Full(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
        ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) : throw new ArgumentException(Texts.Format(TextKey.PathNotFull, path), nameof(path));

    /// <summary>Si es esa carpeta o está dentro, a cualquier profundidad.</summary>
    public static bool IsIn(string folder, string path) => Paths.IsAt(at => Paths.Comparer.Equals(at, folder), path);

    /// <summary>Lo que hay de esa ruta por debajo de la carpeta que la contiene; «» si es ella.</summary>
    public static string Below(string folder, string path) => path.Length <= folder.Length ? "" : path[(Path.EndsInDirectorySeparator(folder) ? folder.Length : folder.Length + 1)..];

    /// <summary>El primer nombre por debajo de una carpeta.</summary>
    public static string FirstBelow(string folder, string path) => Below(folder, path).Split(Path.DirectorySeparatorChar, 2)[0];
}
