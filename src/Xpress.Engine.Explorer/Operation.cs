using Xpress.Engine.Explorer.Changes;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Algo que tarda y se hace por detrás: se sigue mirando, copiando o pidiendo otras cosas mientras. Las de un mismo disco van de una en
/// una, en el orden en que se pidieron, vengan del panel que vengan; las de discos distintos, a la vez.
/// </summary>
internal sealed class Operation
{
    private readonly CancellationTokenSource _cancel = new();
    private readonly Tally _tally = new();

    /// <param name="work">Lo que hace. Un error suyo es de lo que se pidió: nunca sale de aquí.</param>
    internal Operation(OperationKind kind, IReadOnlyList<string> paths, Func<Tally, CancellationToken, Task> work)
    {
        (Kind, Paths) = (kind, paths);
        Completion = Task.Run(() => RunAsync(work));
    }

    public OperationKind Kind { get; }

    /// <summary>Lo que se pidió.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>A qué carpetas, si es copiar o mover.</summary>
    public IReadOnlyList<string> Folders { get; init; } = [];

    public OperationState State => Completion.IsCompleted ? OperationState.Done : _tally.Begun ? OperationState.Running : OperationState.Waiting;

    public Task<OperationProgress> ProgressAsync() => _tally.ProgressAsync();

    /// <summary>Termina siempre, y nunca falla: lo que no se pudo lo dice el resultado.</summary>
    public Task<OperationResult> Completion { get; }

    /// <summary>Para entre un fichero y el siguiente; si aún esperaba, no empieza. <see cref="Completion"/> termina cuando ya ha parado.</summary>
    public void Cancel() => _cancel.Cancel();

    private async Task<OperationResult> RunAsync(Func<Tally, CancellationToken, Task> work)
    {
        try
        {
            await work(_tally, _cancel.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested) { return _tally.Result(cancelled: true); }
        catch (Exception e)
        {
            foreach (var path in Paths)
            {
                _tally.Failed(path, e.Message, files: 0);
            }
        }
        return _tally.Result(cancelled: false);
    }
}
