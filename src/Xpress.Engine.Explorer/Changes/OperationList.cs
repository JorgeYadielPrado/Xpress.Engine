using System.Collections.Concurrent;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Las operaciones sin terminar de todos los paneles.</summary>
internal sealed class OperationList
{
    private readonly ConcurrentDictionary<Operation, long> _open = new();
    private long _next;
    private volatile bool _closed;

    /// <summary>En el orden en que se pidieron.</summary>
    public IReadOnlyList<Operation> Open => [.. _open.OrderBy(o => o.Value).Select(o => o.Key).Where(o => o.State != OperationState.Done)];

    public Operation Add(Operation operation)
    {
        foreach (var done in _open.Keys.Where(o => o.State == OperationState.Done))
        {
            _open.TryRemove(done, out _);
        }

        _open[operation] = Interlocked.Increment(ref _next);
        if (_closed)
        {
            operation.Cancel();   // se cerraba justo entonces
        }

        return operation;
    }

    /// <summary>Las para todas y espera a que paren.</summary>
    public async Task CloseAsync()
    {
        _closed = true;
        foreach (var operation in _open.Keys)
        {
            operation.Cancel();
        }

        await Task.WhenAll(_open.Keys.Select(o => o.Completion)).ConfigureAwait(false);
    }
}
