namespace Xpress.Engine.Copy.Next.Platforms.MacOS;

/// <summary>
/// Dos rutas son la misma si macOS abre con ellas el mismo fichero: ni mayúsculas ni la forma de escribir los
/// acentos las distinguen. Un disco exFAT los lista descompuestos y otro no.
/// </summary>
internal sealed class MacPathComparer : StringComparer
{
    public override int Compare(string? x, string? y) => OrdinalIgnoreCase.Compare(Fold(x), Fold(y));

    public override bool Equals(string? x, string? y) => ReferenceEquals(x, y) || OrdinalIgnoreCase.Equals(Fold(x), Fold(y));

    public override int GetHashCode(string obj) => OrdinalIgnoreCase.GetHashCode(Paths.Fold(obj));

    private static string? Fold(string? path) => path is null ? null : Paths.Fold(path);
}
