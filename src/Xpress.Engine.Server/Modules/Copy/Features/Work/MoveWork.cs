using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Work;

/// <summary>Pone unos ficheros que esperan en otro sitio de la lista. Solo en un destino aislado.</summary>
internal sealed class MoveWork : IEndpoint
{
    /// <param name="Before">Delante de cuál; sin él, al final.</param>
    internal sealed record Request(IReadOnlyList<long> Ids, long? Before = null);

    /// <param name="Moved">No, si el destino no es aislado o ya empezaron.</param>
    internal sealed record Response(bool Moved);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/work/move", HandleAsync)
        .WithName("moveWork").WithSummary("Moves some waiting files to another place of the list; only in an isolated target.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, Request request, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        TransferId? before = request.Before is { } file ? new TransferId(file) : null;
        return new Response(await target.Data.MoveInWorkAsync([.. request.Ids.Select(i => new TransferId(i))], before));
    }
}
