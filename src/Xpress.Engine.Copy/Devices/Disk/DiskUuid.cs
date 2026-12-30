using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// Qué aparato es: un <c>uuid</c> en un fichero oculto suyo, y nada más. Se le pone la primera vez y no cambia nunca, tampoco en otro equipo
/// que use el motor. Lo que sí cambia (la sesión, la nota) va aparte, en <see cref="DiskMarker"/>.
/// </summary>
internal static class DiskUuid
{
    private const string _header = "XPRESS-DEVICE";
    private const string _key = "uuid=";

    private static string PathIn(string root) => Path.Combine(root, Paths.DeviceUuid);

    /// <summary>Null, no lo tiene (o está estropeado, y se le pone otro).</summary>
    /// <exception cref="IOException">El aparato no contesta: no se sabe.</exception>
    public static Guid? Read(string root)
    {
        var lines = HiddenFile.Read(PathIn(root))?.ReplaceLineEndings("\n").Split('\n') ?? [];
        return lines.Length > 0 && lines[0] == _header && lines.FirstOrDefault(l => l.StartsWith(_key, StringComparison.Ordinal)) is { } line
            && Guid.TryParse(line[_key.Length..], out var uuid) ? uuid : null;
    }

    public static void Write(IDiskFiles system, string root, Guid uuid) => HiddenFile.Write(system, PathIn(root), $"{_header}\n{_key}{uuid:D}\n");
}
