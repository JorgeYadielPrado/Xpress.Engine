using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>Qué ruta está dentro de qué dispositivo o destino.</summary>
public static class DevicePaths
{
    /// <summary>
    /// ¿Es una carpeta del sistema de ficheros? Un teléfono por MTP tiene raíz <c>mtp://…</c>: sale
    /// en la lista, pero no se puede usar como destino hasta que haya un driver para él.
    /// </summary>
    public static bool IsFolder(string root) => !root.Contains("://", StringComparison.Ordinal);

    /// <summary>
    /// ¿Es una ruta de carpeta que se puede crear en este equipo? No lo es la clave de otro driver
    /// (<c>mtp://…</c>) ni una ruta con <c>:</c> fuera de la letra de unidad (en Windows, la raíz de un
    /// celular convertida por error en <c>…\mtp:\serie\…</c>).
    /// </summary>
    public static bool IsValidFolder(string path)
    {
        if (!IsFolder(path) || !Path.IsPathFullyQualified(path)) return false;
        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
        if (!OperatingSystem.IsWindows()) return true;
        var start = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? 4 : 0;
        return path.IndexOf(':', start + 2) < 0;
    }

    /// <summary>¿<paramref name="path"/> es <paramref name="root"/> o está dentro?</summary>
    public static bool IsUnder(string path, string root)
    {
        // «/» y «C:\» ya acaban en separador; el resto, se le añade.
        var r = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var prefix = Path.EndsInDirectorySeparator(r) ? r : r + Path.DirectorySeparatorChar;
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return path.Equals(r, cmp) || path.StartsWith(prefix, cmp);
    }

    /// <summary>Destinos cuya carpeta está dentro de ese dispositivo.</summary>
    public static IEnumerable<Target> TargetsIn(IReadOnlyList<Target> targets, string root)
    {
        var prefix = WithSeparator(root);
        return targets.Where(t => WithSeparator(t.Root).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// La ruta acabada en un solo separador, para comparar prefijos. «C:\» y «/» ya lo llevan:
    /// <see cref="Path.TrimEndingDirectorySeparator(string)"/> no se lo quita a una raíz, así que
    /// sumarle otro daba «C:\\» y nada estaba nunca dentro del disco del sistema en Windows.
    /// </summary>
    public static string WithSeparator(string path)
    {
        var p = Path.TrimEndingDirectorySeparator(path);
        return Path.EndsInDirectorySeparator(p) ? p : p + Path.DirectorySeparatorChar;
    }
}
