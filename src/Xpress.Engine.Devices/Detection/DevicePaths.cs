using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>Qué ruta está dentro de qué dispositivo o destino.</summary>
internal static class DevicePaths
{
    /// <summary>
    /// ¿Es una ruta de carpeta que se puede crear en este equipo? No lo es la raíz de otro driver
    /// (<c>mtp://…</c>) ni una ruta con <c>:</c> fuera de la letra de unidad.
    /// </summary>
    public static bool IsValidFolder(string path)
    {
        if (DevicePath.IsAddress(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var start = path.StartsWith(@"\\?\", StringComparison.Ordinal) ? 4 : 0;
        return path.IndexOf(':', start + 2) < 0;
    }

    /// <summary>
    /// La ruta acabada en un solo separador, para comparar prefijos. «C:\» y «/» ya lo llevan:
    /// <see cref="Path.TrimEndingDirectorySeparator(string)"/> no se lo quita a una raíz, así que
    /// sumarle otro daba «C:\\» y nada estaba nunca dentro del disco del sistema en Windows. Una dirección va siempre con «/».
    /// </summary>
    public static string WithSeparator(string path)
    {
        if (DevicePath.IsAddress(path))
        {
            return path.TrimEnd('/') + '/';
        }

        var p = Path.TrimEndingDirectorySeparator(path);
        return Path.EndsInDirectorySeparator(p) ? p : p + Path.DirectorySeparatorChar;
    }
}
