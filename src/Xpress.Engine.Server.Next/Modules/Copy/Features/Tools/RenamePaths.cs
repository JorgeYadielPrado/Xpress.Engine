using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Tools;

/// <summary>Cambia muchos nombres por detrás. Los que tienen un problema se dejan.</summary>
internal sealed class RenamePaths : IEndpoint
{
    /// <param name="Steps">Lo que dio la vista previa, o una lista a mano.</param>
    internal sealed record Request(IReadOnlyList<RenameStepView> Steps);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/rename", HandleAsync)
        .WithName("renamePaths").WithSummary("Renames many files in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, RunningOperations operations)
    {
        return Task.FromResult<Result<OperationStarted>>(operations.Add(explorer.Tools.Rename([.. request.Steps.Select(s => s.ToStep())])));
    }
}
