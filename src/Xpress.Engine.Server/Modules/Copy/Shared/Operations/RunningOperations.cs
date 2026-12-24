using System.Collections.Concurrent;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Operations;

/// <summary>Una operación con su id.</summary>
internal sealed record NumberedOperation(long Id, ITracked Work);

/// <summary>Las operaciones que se pidieron, por su id. Las terminadas se quedan hasta que se quitan: se puede preguntar cómo acabaron.</summary>
internal sealed class RunningOperations(CopyErrors errors)
{
    private readonly ConcurrentDictionary<long, NumberedOperation> _all = [];
    private long _last;

    /// <summary>Las que no han acabado, en el orden en que se pidieron.</summary>
    public IReadOnlyList<NumberedOperation> Open => [.. _all.Values.Where(o => o.Work.State != OperationState.Done).OrderBy(o => o.Id)];

    public OperationStarted Add(Operation operation) => Add(new Change(operation));

    public OperationStarted Add(ITracked operation)
    {
        var id = Interlocked.Increment(ref _last);
        _all[id] = new NumberedOperation(id, operation);
        return new OperationStarted(id);
    }

    public Result<NumberedOperation> Find(long id) => _all.TryGetValue(id, out var operation) ? operation : errors.OperationNotFound;

    /// <summary>Lo que encontró una lectura larga, cuando ha acabado. Si falló, lanza lo que le pasó.</summary>
    public async Task<Result<T>> FoundAsync<T>(long id) where T : class
    {
        if (!_all.TryGetValue(id, out var operation) || operation.Work is not Reading<T> reading)
        {
            return errors.OperationNotFound;
        }

        return reading.Found is { IsCompleted: true, IsCanceled: false } ? await reading.Found : errors.OperationNotEnded;
    }

    public void Forget(long id) => _all.TryRemove(id, out _);
}
