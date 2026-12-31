using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>
/// Cómo se llama para otro equipo algo de este: su disco y lo de dentro, siempre con «/» (<c>C/Users/Ana/Película.mkv</c>). Así quien lo
/// recibe lo trata como lo de un disco cualquiera, sea del sistema que sea.
/// </summary>
internal static class GivenNames
{
    private const string _system = "System";   // «/» no tiene nombre

    /// <param name="root">La raíz del disco.</param>
    public static string DiskOf(string root)
    {
        var names = root.Split(['/', '\\', ':'], StringSplitOptions.RemoveEmptyEntries);
        return names.Length == 0 ? _system : OperatingSystem.IsWindows() ? string.Join(' ', names) : names[^1];
    }

    public static string Of(string root, string path)
    {
        var inside = Path.GetRelativePath(root, path);
        return inside == "." ? DiskOf(root) : $"{DiskOf(root)}/{Slashed(inside)}";
    }

    /// <summary>Lo de dentro de una carpeta, con «/».</summary>
    public static string Below(string folder, string path) => Slashed(Path.GetRelativePath(folder, path));

    /// <summary>
    /// Lo que queda de un nombre por debajo de otro, como ruta de este sistema. Null si no está ahí o si se saldría de él: lo que pide otro
    /// equipo no puede llevar a otro sitio.
    /// </summary>
    public static string? Rest(string name, string above)
    {
        if (!name.StartsWith(above + "/", Paths.Comparison))
        {
            return null;
        }

        var parts = name[(above.Length + 1)..].Split('/');
        return parts.All(IsName) ? Path.Combine(parts) : null;
    }

    /// <summary>Vale como nombre de una sola cosa en este sistema.</summary>
    public static bool IsName(string name) => name is not ("" or "." or "..") && name.IndexOfAny(_invalid) < 0;

    private static readonly char[] _invalid = Path.GetInvalidFileNameChars();

    private static string Slashed(string path) => path.Replace(Path.DirectorySeparatorChar, '/');
}
