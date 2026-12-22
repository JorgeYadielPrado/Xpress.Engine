namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Las rutas de un aparato: su raíz y lo de dentro. La raíz puede ser una carpeta (<c>D:\</c>, <c>\\servidor\recurso</c>,
/// <c>/Volumes/X</c>) o una dirección (<c>mtp://serie/almacén</c>), que siempre va con «/». Es el único que las une y las
/// separa. Lo de dentro lleva el separador del sistema.
/// </summary>
internal static class DevicePath
{
    /// <summary>Es una dirección, no una carpeta de este equipo.</summary>
    public static bool IsAddress(string path) => path.Contains("://", StringComparison.Ordinal);

    /// <summary>La raíz como se guarda: completa y sin el separador del final.</summary>
    public static string Root(string root) => IsAddress(root) ? root.TrimEnd('/') : Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public static string Join(string root, string relative) =>
        IsAddress(root) ? $"{root.TrimEnd('/')}/{relative.Replace(Path.DirectorySeparatorChar, '/')}" : Path.Combine(root, relative);

    public static bool IsInside(string root, string path) => IsAddress(root)
        ? path.StartsWith(root.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)
        : !IsAddress(path) && Paths.IsUnder(root, path);

    /// <summary>Lo de dentro.</summary>
    public static string Relative(string root, string path) => IsAddress(root)
        ? path[(root.TrimEnd('/').Length + 1)..].Replace('/', Path.DirectorySeparatorChar) : Path.GetRelativePath(root, path);

    /// <summary>La misma ruta en otra raíz (el aparato volvió en otro sitio).</summary>
    public static string Moved(string from, string to, string path) => IsInside(from, path) ? Join(to, Relative(from, path)) : path;
}
