namespace Xpress.Engine.Devices.Platforms;

/// <summary>Una línea de <c>/proc/self/mounts</c>: qué se montó, dónde y con qué sistema de ficheros.</summary>
internal readonly record struct LinuxMount(string Source, string Target, string Format)
{
    public bool IsDisk => Source.StartsWith("/dev/", StringComparison.Ordinal) && !Source.StartsWith("/dev/loop", StringComparison.Ordinal);
}

/// <summary>Lo montado en Linux. Es el único que lee esa lista; leerla no toca ningún disco.</summary>
internal static class LinuxMounts
{
    public const string File = "/proc/self/mounts";

    /// <summary>Vacío si no se puede leer.</summary>
    public static IReadOnlyList<LinuxMount> Read(string path = File)
    {
        try
        {
            return [.. Parse(System.IO.File.ReadLines(path))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    public static IEnumerable<LinuxMount> Parse(IEnumerable<string> lines) =>
        lines.Select(line => line.Split(' ')).Where(parts => parts.Length > 2).Select(parts => new LinuxMount(Unescape(parts[0]), Unescape(parts[1]), parts[2]));

    /// <summary>Lo que hay montado justo en esa ruta. Si se montó encima otra cosa, manda la última.</summary>
    public static LinuxMount? At(string root)
    {
        var target = root == "/" ? root : Path.TrimEndingDirectorySeparator(root);
        return Read().Where(m => m.Target == target).Select(m => (LinuxMount?)m).LastOrDefault();
    }

    /// <summary>El sistema escribe así los espacios, tabuladores, saltos de línea y barras invertidas de una ruta.</summary>
    private static string Unescape(string text) => text.Replace("\\040", " ", StringComparison.Ordinal).Replace("\\011", "\t", StringComparison.Ordinal)
        .Replace("\\012", "\n", StringComparison.Ordinal).Replace("\\134", "\\", StringComparison.Ordinal);
}
