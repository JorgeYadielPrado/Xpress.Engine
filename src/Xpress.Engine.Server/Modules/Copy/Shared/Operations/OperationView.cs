using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Operations;

/// <summary>Se está haciendo por detrás: se sigue por su id.</summary>
internal sealed record OperationStarted(long Operation);

/// <summary>Una operación, como la ve la app.</summary>
/// <param name="Paths">Lo que se pidió.</param>
/// <param name="Folders">A qué carpetas, si es copiar o mover.</param>
/// <param name="Files">Los ya vistos.</param>
/// <param name="Total">Los que son; crece mientras se cuentan.</param>
/// <param name="Result">Cómo acabó; no viene hasta entonces.</param>
internal sealed record OperationView(
    long Id, WorkKind Kind, OperationState State, IReadOnlyList<string> Paths, IReadOnlyList<string> Folders, int Files, int Total, long Bytes, long TotalBytes, OperationView.Outcome? Result)
{
    /// <param name="Files">Los hechos.</param>
    /// <param name="Failed">Lo que no se pudo; lo demás se hizo igual.</param>
    /// <param name="IsCancelled">Se paró antes de acabar.</param>
    internal sealed record Outcome(int Files, long Bytes, IReadOnlyList<Failure> Failed, bool IsCancelled);

    public static async Task<OperationView> OfAsync(NumberedOperation operation)
    {
        var work = operation.Work;
        var state = work.State;
        var progress = await work.ProgressAsync();
        var result = state == OperationState.Done ? await work.Completion : null;
        return new OperationView(operation.Id, work.Kind, state, work.Paths, work.Folders, progress.Files, progress.Total, progress.Bytes, progress.TotalBytes,
            result is null ? null : new Outcome(result.Files, result.Bytes, Failure.Of(result.Failed), result.Cancelled));
    }
}

/// <summary>Algo que no se pudo, y por qué.</summary>
internal sealed record Failure(string Path, string Reason)
{
    public static IReadOnlyList<Failure> Of(IReadOnlyList<ChangeFailure> failed) => [.. failed.Select(f => new Failure(f.Path, f.Reason))];
}
