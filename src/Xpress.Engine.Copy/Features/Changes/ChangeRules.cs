namespace Xpress.Engine.Copy.Features.Changes;

/// <summary>Las rutas que alguien pide tocar en un destino. Puro.</summary>
internal static class ChangeRules
{
    /// <summary>
    /// La ruta relativa con el separador del sistema. Null si no es de dentro del destino o es su raíz: el motor no
    /// aparta un dispositivo entero.
    /// </summary>
    public static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
        {
            return null;
        }

        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts[^1].Length == 0)
        {
            parts = parts[..^1];
        }

        return parts.Length == 0 || parts.Any(p => p is "" or "." or "..") ? null : string.Join(Path.DirectorySeparatorChar, parts);
    }

    /// <summary>
    /// El primero de los ficheros que se copian o esperan turno que está en esas rutas, o dentro. Se sube desde cada
    /// uno: con miles pedidas y miles abiertas no se comparan todas con todas.
    /// </summary>
    public static string? BusyAt(IReadOnlyList<string> items, IReadOnlyCollection<string> open)
    {
        if (open.Count == 0)
        {
            return null;
        }

        var wanted = items.ToHashSet(Paths.Comparer);
        return open.FirstOrDefault(path => Paths.IsAt(wanted.Contains, path));
    }

    /// <summary>
    /// Dónde está ahora un fichero después de esos cambios de nombre, en orden; la misma ruta si ninguno le toca.
    /// </summary>
    public static string After(string path, IReadOnlyList<(string From, string To)> renames)
    {
        foreach (var (from, to) in renames)
        {
            for (var at = path; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
            {
                if (!Paths.Comparer.Equals(at, from))
                {
                    continue;
                }

                path = to + path[at.Length..];
                break;
            }
        }

        return path;
    }
}
