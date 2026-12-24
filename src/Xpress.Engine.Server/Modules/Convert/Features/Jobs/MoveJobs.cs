using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Cambia el orden de la cola.</summary>
internal sealed class MoveJobs : IEndpoint
{
    /// <param name="Before">Delante de cuál; sin él, al final.</param>
    internal sealed record Request(IReadOnlySet<Guid> Ids, Guid? Before = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs/move", HandleAsync)
        .WithName("moveConversions").WithSummary("Changes the order of the queue.");

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        engine.Queue.Move(request.Ids, request.Before);
        return Task.FromResult(Result.Done);
    }
}
