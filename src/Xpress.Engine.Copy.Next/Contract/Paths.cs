namespace Xpress.Engine.Copy.Next;

/// <summary>Cómo se comparan las rutas: sin distinguir mayúsculas donde el sistema no las distingue.</summary>
internal static class Paths
{
    public static StringComparer Comparer { get; } = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    public static StringComparison Comparison { get; } = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>La marca de sesión del motor en la raíz de un destino: nunca se copia ni se pisa.</summary>
    public const string SessionMarker = ".xpress-session";

    /// <summary>Extensión de los parciales: un fichero a medio escribir.</summary>
    public const string PartExtension = ".xpart";

    /// <summary>¿Es algo que el motor nunca copia (parciales y marcas)?</summary>
    public static bool IsEngineFile(string path)
    {
        var name = Path.GetFileName(path);
        return name.EndsWith(PartExtension, StringComparison.OrdinalIgnoreCase)
            || name.Equals(SessionMarker, StringComparison.OrdinalIgnoreCase);
    }
}
