namespace Xpress.Engine.Copy;

/// <summary>
/// Las rutas de un aparato: su raíz y lo de dentro. La raíz puede ser una carpeta (<c>D:\</c>, <c>\\servidor\recurso</c>,
/// <c>/Volumes/X</c>) o una dirección (<c>mtp://serie/almacén</c>), que siempre va con «/». Es el único que las une y las
/// separa. Lo de dentro lleva el separador del sistema.
/// </summary>
internal static class DevicePath
{
    /// <summary>Es una dirección, no una carpeta de este equipo.</summary>
    public static bool IsAddress(string path) => path.Contains("://", StringComparison.Ordinal);

    /// <summary>
    /// Con quién se habla para tocar esa ruta, si solo hace una cosa a la vez: el celular (<c>mtp://serie</c>), con todos sus almacenes. Null: es
    /// una carpeta, y puede con varias.
    /// </summary>
    public static string? LineOf(string path) => IsAddress(path) ? Upto(path, 1) : null;

    /// <summary>La raíz de una dirección: su aparato y su almacén.</summary>
    public static string RootOf(string address) => Upto(address, 2);

    private static string Upto(string address, int names)
    {
        var at = address.IndexOf("://", StringComparison.Ordinal) + 2;
        for (; names > 0 && at >= 0; names--)
        {
            at = address.IndexOf('/', at + 1);
        }

        return at < 0 ? address : address[..at];
    }

    /// <summary>La raíz como se guarda: completa y sin el separador del final.</summary>
    public static string Root(string root) => Full(root);

    /// <summary>La ruta completa, sin el separador del final.</summary>
    public static string Full(string root) => IsAddress(root) ? root.TrimEnd('/') : Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public static string Join(string root, string relative) =>
        IsAddress(root) ? $"{root.TrimEnd('/')}/{relative.Replace(Path.DirectorySeparatorChar, '/')}" : Path.Combine(root, relative);

    public static bool IsInside(string root, string path) => IsAddress(root)
        ? path.StartsWith(root.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)
        : !IsAddress(path) && Paths.IsUnder(root, path);

    /// <summary>Lo de dentro.</summary>
    public static string Relative(string root, string path) => IsAddress(root)
        ? path.Length <= root.TrimEnd('/').Length ? "" : path[(root.TrimEnd('/').Length + 1)..].Replace('/', Path.DirectorySeparatorChar) : Path.GetRelativePath(root, path);

    /// <summary>La misma ruta en otra raíz (el aparato volvió en otro sitio).</summary>
    public static string Moved(string from, string to, string path) => IsInside(from, path) ? Join(to, Relative(from, path)) : path;
}
