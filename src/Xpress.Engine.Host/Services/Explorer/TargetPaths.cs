namespace Xpress.Engine.Host.Services;

/// <summary>Rutas relativas que pide la interfaz, resueltas dentro de un destino sin poder salir de él.</summary>
internal static class TargetPaths
{
    /// <summary>Ruta completa de algo dentro del destino, o null si sale de él.</summary>
    public static string? Inside(Target target, string? relative) => Inside(target.Root, relative);

    /// <summary>
    /// Ruta completa de algo dentro de <paramref name="targetRoot"/>, o null si sale de él. La raíz de un
    /// disco (E:\ en Windows, / en Mac y Linux) ya acaba en separador: no se le añade otro.
    /// </summary>
    internal static string? Inside(string targetRoot, string? relative)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetRoot));
        if (string.IsNullOrWhiteSpace(relative)) return root;
        if (Path.IsPathRooted(relative) || relative.Split('/', '\\').Any(p => p == "..")) return null;
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && full.Length > prefix.Length ? full : null;
    }
}
