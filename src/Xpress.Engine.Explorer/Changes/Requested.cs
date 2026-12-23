using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Lo que se pide cambiar. Puro.</summary>
internal static class Requested
{
    /// <summary>Las rutas completas, sin repetir y sin lo que ya va dentro de otra: se puede seleccionar una carpeta y algo suyo.</summary>
    public static IReadOnlyList<string> Outermost(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) throw new ArgumentException(Texts.Format(TextKey.NothingAsked), nameof(paths));
        List<string> all = [.. paths.Select(FilePath.Full).Distinct(Paths.Comparer)];
        var asked = all.ToHashSet(Paths.Comparer);
        return [.. all.Where(p => Path.GetDirectoryName(p) is not { } above || !Paths.IsAt(asked.Contains, above))];
    }

    /// <summary>Un nombre que se le puede poner a algo, sin los espacios de alrededor.</summary>
    public static string Name(string? name)
    {
        name = name?.Trim() ?? "";
        if (name.Length == 0) throw new ArgumentException(Texts.Format(TextKey.NameMissing), nameof(name));
        // Las dos barras en todos los sistemas: un disco pasa de un equipo a otro.
        if (name is "." or ".." || name.AsSpan().ContainsAny('/', '\\') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException(Texts.Format(TextKey.InvalidName, name), nameof(name));
        return name;
    }
}
