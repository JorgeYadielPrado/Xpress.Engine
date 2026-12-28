using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Operations;

/// <summary>Qué se hace por detrás. Los de <see cref="OperationKind"/>, con su mismo nombre, y las lecturas largas de las herramientas.</summary>
internal enum WorkKind { Delete, Recycle, Copy, Move, Apart, Rename, Sync, Remove, Learn, Compare, Duplicates, Checksums, Check }

/// <summary>Algo que se hace por detrás y se sigue por su id.</summary>
internal interface ITracked
{
    public WorkKind Kind { get; }

    /// <summary>Lo que se pidió.</summary>
    public IReadOnlyList<string> Paths { get; }

    /// <summary>A qué carpetas, si es copiar o mover.</summary>
    public IReadOnlyList<string> Folders => [];

    public OperationState State { get; }

    /// <summary>Termina siempre y nunca falla.</summary>
    public Task<OperationResult> Completion { get; }

    public Task<OperationProgress> ProgressAsync();

    public void Cancel();
}

/// <summary>Una operación del explorador.</summary>
internal sealed class Change(Operation operation) : ITracked
{
    public WorkKind Kind { get; } = Enum.Parse<WorkKind>(operation.Kind.ToString());

    public IReadOnlyList<string> Paths => operation.Paths;

    public IReadOnlyList<string> Folders => operation.Folders;

    public OperationState State => operation.State;

    public Task<OperationResult> Completion => operation.Completion;

    public Task<OperationProgress> ProgressAsync() => operation.ProgressAsync();

    public void Cancel() => operation.Cancel();
}
