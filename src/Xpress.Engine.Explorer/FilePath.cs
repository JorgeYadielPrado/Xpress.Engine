using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Las rutas del explorador: siempre completas, para que dos paneles hablen de lo mismo aunque miren discos distintos. Una puede ser una carpeta
/// de este equipo o una dirección (<c>mtp://serie/almacén/DCIM</c>), que el sistema no sabe partir: es el único que las une y las separa.
/// </summary>
internal static class FilePath
{
    /// <summary>La ruta como se guarda: completa y sin separador al final. Lanza si no es completa: el explorador no tiene «carpeta actual».</summary>
    public static string Full(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !IsFull(path))
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.PathNotFull, path);
        }

        return DevicePath.IsAddress(path) ? path.TrimEnd('/') : Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>En una dirección, sin nombres vacíos ni «..»: nadie los quita y se saldría de donde parece.</summary>
    private static bool IsFull(string path) => DevicePath.IsAddress(path)
        ? !path.TrimEnd('/')[(path.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/').Any(name => name is "" or "." or "..") : Path.IsPathFullyQualified(path);

    /// <summary>La carpeta que lo contiene. Null si no hay más arriba.</summary>
    public static string? Parent(string path)
    {
        if (!DevicePath.IsAddress(path))
        {
            return Path.GetDirectoryName(path);
        }

        var above = path[..path.LastIndexOf('/')];
        return above.EndsWith('/') ? null : above;
    }

    public static string Name(string path) => Path.GetFileName(path);

    /// <summary>Lo de dentro de una carpeta. «» es ella.</summary>
    public static string Join(string folder, string relative) => relative.Length == 0 ? folder : DevicePath.Join(folder, relative);

    /// <summary>Si es esa carpeta o está dentro, a cualquier profundidad.</summary>
    public static bool IsIn(string folder, string path) => DevicePath.IsAddress(folder)
        ? Paths.Comparer.Equals(folder, path) || DevicePath.IsInside(folder, path) : !DevicePath.IsAddress(path) && Paths.IsAt(at => Paths.Comparer.Equals(at, folder), path);

    /// <summary>Si es alguna de esas o está dentro de alguna.</summary>
    public static bool IsInAny(IReadOnlySet<string> folders, string path)
    {
        for (var at = path; !string.IsNullOrEmpty(at); at = Parent(at))
        {
            if (folders.Contains(at))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Lo que hay de esa ruta por debajo de la carpeta que la contiene, con el separador del sistema; «» si es ella.</summary>
    public static string Below(string folder, string path)
    {
        if (path.Length <= folder.Length)
        {
            return "";
        }

        return DevicePath.IsAddress(folder) ? DevicePath.Relative(folder, path) : path[(Path.EndsInDirectorySeparator(folder) ? folder.Length : folder.Length + 1)..];
    }

    /// <summary>Un «._nombre» de macOS: guarda lo que el disco no sabe guardar de su fichero, y va y viene con él.</summary>
    public static bool IsSidecar(string path) => Name(path).StartsWith("._", StringComparison.Ordinal);

    /// <summary>Si está en la papelera de un disco: lo que se manda ahí se fue, aunque para el sistema solo cambie de sitio.</summary>
    public static bool IsInBin(string path)
    {
        for (var at = path; !string.IsNullOrEmpty(at); at = Parent(at))
        {
            if (Name(at) is var name && (name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase) || name is ".Trash" or ".Trashes" || name.StartsWith(".Trash-", StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>El primer nombre por debajo de una carpeta.</summary>
    public static string FirstBelow(string folder, string path) => Below(folder, path).Split(Path.DirectorySeparatorChar, 2)[0];
}
