using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Las carpetas que tiene abiertas la app, y nada más, se observan.</summary>
internal sealed class OpenFolders(FileExplorer explorer)
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly Dictionary<string, IDisposable?> _open = [];

    public async Task SetAsync(IReadOnlyList<string> folders)
    {
        await _turn.WaitAsync();
        try
        {
            foreach (var closed in _open.Keys.Except(folders).ToList())
            {
                _open.Remove(closed, out var observed);
                observed?.Dispose();
            }
            foreach (var folder in folders.Except(_open.Keys).ToList())
            {
                _open[folder] = await explorer.ObserveAsync(folder);
            }
        }
        finally { _turn.Release(); }
    }
}
