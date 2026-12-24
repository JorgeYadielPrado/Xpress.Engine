using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Los nombres cogidos de una carpeta, y uno libre parecido. Puro.</summary>
internal sealed class FreeNames(IEnumerable<string> taken)
{
    private readonly HashSet<string> _taken = new(taken.Select(Paths.Fold), Paths.Comparer);

    public bool IsTaken(string name) => _taken.Contains(Paths.Fold(name));

    /// <summary>Se queda con ese nombre, o con el primero libre: «a (2).txt».</summary>
    public string Take(string name, bool isFolder)
    {
        // Lo que empieza por punto y no tiene otro no es una extensión: «.gitignore (2)».
        var extension = isFolder ? "" : Path.GetExtension(name);
        if (extension.Length == name.Length)
        {
            extension = "";
        }

        var stem = name[..^extension.Length];
        for (var n = 2; !_taken.Add(Paths.Fold(name)); n++)
        {
            name = $"{stem} ({n}){extension}";
        }

        return name;
    }
}
