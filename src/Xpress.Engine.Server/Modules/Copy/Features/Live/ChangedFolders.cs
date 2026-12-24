using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Modules.Copy.Features.Live;

/// <summary>Las carpetas que cambian, desde que se crea: se van juntando y se cogen de una vez.</summary>
internal sealed class ChangedFolders : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _sync = new();
    private readonly Task _listening;
    private HashSet<string> _changed = [];

    public ChangedFolders(FileExplorer explorer) => _listening = ListenAsync(explorer.ReadChangesAsync(_stop.Token));

    public IReadOnlyCollection<string> Take()
    {
        lock (_sync)
        {
            var taken = _changed;
            if (taken.Count > 0)
            {
                _changed = [];
            }

            return taken;
        }
    }

    private async Task ListenAsync(IAsyncEnumerable<string> changes)
    {
        await foreach (var folder in changes)
        {
            lock (_sync)
            {
                _changed.Add(folder);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _listening.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _stop.Dispose();
    }
}
