using System.Collections.Concurrent;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;

/// <summary>Una operación con su id.</summary>
internal sealed record NumberedOperation(long Id, Operation Work);

/// <summary>Las operaciones que se pidieron, por su id. Las terminadas se quedan hasta que se quitan: se puede preguntar cómo acabaron.</summary>
internal sealed class RunningOperations(CopyErrors errors)
{
    private readonly ConcurrentDictionary<long, NumberedOperation> _all = [];
    private long _last;

    /// <summary>Las que no han acabado, en el orden en que se pidieron.</summary>
    public IReadOnlyList<NumberedOperation> Open => [.. _all.Values.Where(o => o.Work.State != OperationState.Done).OrderBy(o => o.Id)];

    public OperationStarted Add(Operation operation)
    {
        var id = Interlocked.Increment(ref _last);
        _all[id] = new NumberedOperation(id, operation);
        return new OperationStarted(id);
    }

    public Result<NumberedOperation> Find(long id) => _all.TryGetValue(id, out var operation) ? operation : errors.OperationNotFound;

    public void Forget(long id) => _all.TryRemove(id, out _);
}
