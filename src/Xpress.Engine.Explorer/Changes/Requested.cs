using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Lo que se pide cambiar. Puro.</summary>
internal static class Requested
{
    /// <summary>Las rutas completas, sin repetir y sin lo que ya va dentro de otra: se puede seleccionar una carpeta y algo suyo.</summary>
    public static IReadOnlyList<string> Outermost(IReadOnlyList<string> paths)
    {
        var all = Each(paths);
        var asked = all.ToHashSet(Paths.Comparer);
        return [.. all.Where(p => Path.GetDirectoryName(p) is not { } above || !Paths.IsAt(asked.Contains, above))];
    }

    /// <summary>Las rutas completas, sin repetir.</summary>
    public static IReadOnlyList<string> Each(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return paths.Count > 0 ? [.. paths.Select(FilePath.Full).Distinct(Paths.Comparer)] : throw new ArgumentException(Texts.Format(TextKey.NothingAsked), nameof(paths));
    }

    /// <summary>Un disco entero no se borra, ni se mueve, ni se le cambia el nombre como a una carpeta.</summary>
    public static void NotWholeDisk(DeviceTable devices, string path)
    {
        if (Paths.Comparer.Equals(path, FilePath.Full(devices.Of(path).Root))) throw new ArgumentException(Texts.Format(TextKey.WholeDisk, path), nameof(path));
    }

    /// <summary>Un nombre que se le puede poner a algo, sin los espacios de alrededor.</summary>
    public static string Name(string? name)
    {
        name = name?.Trim() ?? "";
        return NameProblem(name) is { } problem ? throw new ArgumentException(problem, nameof(name)) : name;
    }

    /// <summary>Por qué algo no se puede llamar así. Null si se puede.</summary>
    public static string? NameProblem(string name)
    {
        if (name.Length == 0) return Texts.Format(TextKey.NameMissing);
        // Las dos barras en todos los sistemas: un disco pasa de un equipo a otro.
        return name is "." or ".." || name.AsSpan().ContainsAny('/', '\\') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? Texts.Format(TextKey.InvalidName, name) : null;
    }
}
