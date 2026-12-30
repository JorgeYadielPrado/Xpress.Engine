namespace Xpress.Engine.Copy;

/// <summary>Cómo se comparan las rutas: sin distinguir mayúsculas donde el sistema no las distingue.</summary>
internal static class Paths
{
    public static StringComparer Comparer { get; } = Platforms.Platform.Current.PathComparer;

    public static StringComparison Comparison { get; } = Platforms.Platform.Current.PathComparison;

    /// <summary>
    /// La forma común de un nombre, para reconocer el mismo escrito de dos maneras: los acentos compuestos («ó»), y
    /// sin el BOM inicial que macOS quita al listar en exFAT. Lo que es ASCII (casi todo) vuelve tal cual.
    /// </summary>
    public static string Fold(string path)
    {
        if (System.Text.Ascii.IsValid(path))
        {
            return path;
        }

        try
        {
            return path.Replace("\uFEFF", "", StringComparison.Ordinal).Normalize(System.Text.NormalizationForm.FormC);
        }
        catch (ArgumentException) { return path; }   // no es Unicode válido: tal cual
    }

    /// <summary>La marca de sesión del motor en la raíz de un destino: nunca se copia ni se pisa.</summary>
    public const string SessionMarker = ".xpress-session";

    /// <summary>El fichero que dice qué aparato es, en la raíz de un destino: tampoco se copia ni se pisa.</summary>
    public const string DeviceUuid = ".xpress-device";

    /// <summary>Si es la marca de sesión o el que dice qué aparato es, también mientras se escribe.</summary>
    public static bool IsMarker(string path) =>
        Path.GetFileName(PartNames.IsOurs(path) ? PartNames.FileOf(path) : path) is var name
        && (name.Equals(SessionMarker, StringComparison.OrdinalIgnoreCase) || name.Equals(DeviceUuid, StringComparison.OrdinalIgnoreCase));

    /// <summary>Los atributos con que el sistema oculta algo.</summary>
    public const FileAttributes Hidden = FileAttributes.Hidden | FileAttributes.System;

    /// <summary>Si nace oculto solo por su nombre, sin mirar el disco: en macOS y Linux, con un punto delante; en Windows, nunca.</summary>
    public static bool IsHiddenByName(string path) => Platforms.Platform.Current.HidesByName && HasDotName(path);

    /// <summary>Un punto delante: así se oculta algo en macOS, en Linux y en un celular, lo mire quien lo mire.</summary>
    public static bool HasDotName(string path) => Path.GetFileName(path).StartsWith('.');

    /// <summary>¿Está <paramref name="path"/> dentro de <paramref name="root"/>?</summary>
    public static bool IsUnder(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != "." && relative.Split(Path.DirectorySeparatorChar, 2)[0] != ".." && !Path.IsPathRooted(relative);
    }

    /// <summary>Si <paramref name="path"/>, o alguna carpeta que la contiene, es de esas.</summary>
    public static bool IsAt(Func<string, bool> has, string path)
    {
        for (var at = path; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at))
        {
            if (has(at))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>¿Es algo que el motor nunca copia (parciales y marcas)?</summary>
    public static bool IsEngineFile(string path) => PartNames.IsPart(path) || IsMarker(path);
}
