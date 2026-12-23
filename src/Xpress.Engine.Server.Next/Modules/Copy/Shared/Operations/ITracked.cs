using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;

/// <summary>Qué se hace por detrás. Los de <see cref="OperationKind"/>, con su mismo nombre, y las lecturas largas de las herramientas.</summary>
internal enum WorkKind { Delete, Recycle, Copy, Move, Rename, Sync, Remove, Learn, Compare, Duplicates, Checksums, Check }

/// <summary>Algo que se hace por detrás y se sigue por su id.</summary>
internal interface ITracked
{
    WorkKind Kind { get; }

    /// <summary>Lo que se pidió.</summary>
    IReadOnlyList<string> Paths { get; }

    OperationState State { get; }

    /// <summary>Termina siempre y nunca falla.</summary>
    Task<OperationResult> Completion { get; }

    Task<OperationProgress> ProgressAsync();

    void Cancel();
}

/// <summary>Una operación del explorador.</summary>
internal sealed class Change(Operation operation) : ITracked
{
    public WorkKind Kind { get; } = Enum.Parse<WorkKind>(operation.Kind.ToString());

    public IReadOnlyList<string> Paths => operation.Paths;

    public OperationState State => operation.State;

    public Task<OperationResult> Completion => operation.Completion;

    public Task<OperationProgress> ProgressAsync() => operation.ProgressAsync();

    public void Cancel() => operation.Cancel();
}
