namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>En una carpeta que no interesa no se entra, tampoco en las de dentro. Se pregunta una vez por cada una.</summary>
internal sealed class WantedFolders(Func<string, bool> wants)
{
    private readonly Dictionary<string, bool> _known = [];

    /// <param name="top">La que se recorre: esa siempre interesa.</param>
    public bool Has(string path, string top)
    {
        var at = path.LastIndexOf('/');
        if (at <= top.Length)
        {
            return true;
        }

        var folder = path[..at];
        return _known.TryGetValue(folder, out var known) ? known : _known[folder] = Has(folder, top) && wants(folder);
    }
}
