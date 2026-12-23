using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;

/// <summary>Una lectura larga: no cambia nada, y al acabar tiene lo que encontró.</summary>
internal sealed class Reading<T> : ITracked, IProgress<OperationProgress>
{
    private readonly CancellationTokenSource _cancel = new();
    private OperationProgress _progress = new(0, 0, 0, 0);

    public Reading(WorkKind kind, IReadOnlyList<string> paths, Func<IProgress<OperationProgress>, CancellationToken, Task<T>> read)
    {
        (Kind, Paths) = (kind, paths);
        Found = Task.Run(() => read(this, _cancel.Token));
        Completion = EndAsync();
    }

    public WorkKind Kind { get; }

    public IReadOnlyList<string> Paths { get; }

    /// <summary>Lo que encontró. Falla si no se pudo.</summary>
    public Task<T> Found { get; }

    public Task<OperationResult> Completion { get; }

    public OperationState State => Completion.IsCompleted ? OperationState.Done : OperationState.Running;

    public Task<OperationProgress> ProgressAsync() => Task.FromResult(Volatile.Read(ref _progress));

    public void Cancel() => _cancel.Cancel();

    void IProgress<OperationProgress>.Report(OperationProgress value) => Volatile.Write(ref _progress, value);

    private async Task<OperationResult> EndAsync()
    {
        await ((Task)Found).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var seen = Volatile.Read(ref _progress);
        return new OperationResult(seen.Files, seen.Bytes, Found.Exception?.InnerException is { } why ? [.. Paths.Select(p => new ChangeFailure(p, why.Message))] : [], Found.IsCanceled);
    }
}
