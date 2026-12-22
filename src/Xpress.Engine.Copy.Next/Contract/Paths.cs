namespace Xpress.Engine.Copy.Next;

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
        if (System.Text.Ascii.IsValid(path)) return path;
        try { return path.Replace("\uFEFF", "", StringComparison.Ordinal).Normalize(System.Text.NormalizationForm.FormC); }
        catch (ArgumentException) { return path; }   // no es Unicode válido: tal cual
    }

    /// <summary>La marca de sesión del motor en la raíz de un destino: nunca se copia ni se pisa.</summary>
    public const string SessionMarker = ".xpress-session";

    /// <summary>Extensión de los parciales: un fichero a medio escribir.</summary>
    public const string PartExtension = ".xpart";

    /// <summary>¿Está <paramref name="path"/> dentro de <paramref name="root"/>?</summary>
    public static bool IsUnder(string root, string path)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != "." && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    /// <summary>Si <paramref name="path"/>, o alguna carpeta que la contiene, es de esas.</summary>
    public static bool IsAt(Func<string, bool> has, string path)
    {
        for (var at = path; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at)) if (has(at)) return true;
        return false;
    }

    /// <summary>La misma ruta, con <paramref name="from"/> cambiado por <paramref name="to"/> (un destino que volvió en otra raíz).</summary>
    public static string Rebase(string from, string to, string path) =>
        IsUnder(from, path) ? Path.Combine(to, Path.GetRelativePath(from, path)) : path;

    /// <summary>¿Es algo que el motor nunca copia (parciales y marcas)?</summary>
    public static bool IsEngineFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(PartExtension, StringComparison.OrdinalIgnoreCase)
            || name.Equals(SessionMarker, StringComparison.OrdinalIgnoreCase);
    }
}
