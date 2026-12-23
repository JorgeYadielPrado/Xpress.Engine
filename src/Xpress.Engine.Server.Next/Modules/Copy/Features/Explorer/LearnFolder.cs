using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Lee por adelantado una carpeta y las de dentro, por detrás.</summary>
internal sealed class LearnFolder : IEndpoint
{
    /// <param name="Levels">Cuántas por debajo; sin él, todas.</param>
    internal sealed record Request(string Folder, int? Levels = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/learn", HandleAsync)
        .WithName("learnFolder").WithSummary("Reads a folder ahead, in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, RunningOperations operations)
    {
        return Task.FromResult<Result<OperationStarted>>(operations.Add(explorer.Learn(request.Folder, request.Levels ?? int.MaxValue)));
    }
}
