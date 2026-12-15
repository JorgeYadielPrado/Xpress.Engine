namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Las rutas completas de un destino: su raíz más la ruta dentro de él. Una raíz que es una carpeta
/// de este equipo se trata con <see cref="Path"/>, como siempre. Una que es una dirección
/// (<c>mtp://serie/almacén/</c>, <c>xpress://…</c>) nunca pasa por <see cref="Path"/>: lo convertiría
/// en una ruta de la carpeta actual y, en Windows, cambiaría sus <c>/</c> por <c>\</c>. Se compone a
/// mano con <c>/</c>: <c>mtp://serie/almacén/Show/e0.bin</c>.
/// <para>Las rutas dentro del destino (relativas) siguen con el separador del sistema, como el resto del engine.</para>
/// </summary>
internal static class TargetPaths
{
    /// <summary>¿Es una dirección y no una carpeta de este equipo?</summary>
    public static bool IsUri(string root) => root.Contains("://", StringComparison.Ordinal);

    /// <summary>La raíz para componer y comparar: una carpeta, completa y sin separador final (salvo la de un volumen); una dirección, sin <c>/</c> final.</summary>
    public static string Root(string root)
    {
        if (IsUri(root)) return root.TrimEnd('/');
        var full = Path.GetFullPath(root);
        return Path.GetPathRoot(full) is { } volume && Planner.PathComparer.Equals(full, volume) ? full : Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>La ruta completa de <paramref name="relative"/> dentro de la raíz (vacía: la raíz).</summary>
    public static string Combine(string root, string relative)
    {
        if (!IsUri(root)) return Path.GetFullPath(Path.Combine(root, relative));
        var parts = relative.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? root.TrimEnd('/') : root.TrimEnd('/') + "/" + string.Join('/', parts);
    }

    /// <summary>Lo mismo, por partes.</summary>
    public static string Combine(string root, IEnumerable<string> parts) => Combine(root, string.Join('/', parts));

    /// <summary>La ruta dentro del destino de una ruta completa, con el separador del sistema ("" es la raíz).</summary>
    public static string Relative(string root, string full)
    {
        if (!IsUri(root)) return Path.GetRelativePath(root, full) is "." ? "" : Path.GetRelativePath(root, full);
        var prefix = root.TrimEnd('/');
        var rest = full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full[prefix.Length..] : full;
        return string.Join(Path.DirectorySeparatorChar, rest.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>La carpeta que contiene una ruta completa (null si es la raíz de una dirección o de un volumen).</summary>
    public static string? Parent(string full)
    {
        if (!IsUri(full)) return Path.GetDirectoryName(full);
        var trimmed = full.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash <= trimmed.IndexOf("://", StringComparison.Ordinal) + 2 ? null : trimmed[..slash];
    }

    /// <summary>El nombre del fichero o carpeta de una ruta completa.</summary>
    public static string Name(string full) =>
        IsUri(full) ? full.TrimEnd('/')[(full.TrimEnd('/').LastIndexOf('/') + 1)..] : Path.GetFileName(full);

    /// <summary>¿<paramref name="path"/> está dentro de <paramref name="folder"/> (sin ser ella)?</summary>
    public static bool IsInside(string path, string folder)
    {
        if (IsUri(folder)) return path.StartsWith(folder.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(folder.TrimEnd(Path.DirectorySeparatorChar) + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
