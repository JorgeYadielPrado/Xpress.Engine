using System.Collections.Concurrent;

namespace Xpress.Engine.Index.Places;

/// <summary>En cada disco se lee un solo sitio entero a la vez: dos a la par lo harían saltar de uno a otro.</summary>
internal sealed class VolumeTurns
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _turns = new();

    public async Task RunAsync(string mount, Func<Task> work, CancellationToken cancel)
    {
        var turn = _turns.GetOrAdd(mount, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            await work().ConfigureAwait(false);
        }
        finally { turn.Release(); }
    }
}
