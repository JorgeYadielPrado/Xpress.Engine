using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Work;

/// <summary>Quita ficheros de la lista: lo que espera o se copia se cancela, y lo fallido se olvida.</summary>
internal sealed class RemoveWork : IEndpoint
{
    internal sealed record Request(IReadOnlyList<long> Ids);

    internal sealed record Response(int Removed);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/work/remove", HandleAsync)
        .WithName("removeWork").WithSummary("Takes files off the list: cancels what waits or is being copied, forgets what failed.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(int id, Request request, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        return new Response(await target.Data.RemoveFromWorkAsync([.. request.Ids.Select(i => new TransferId(i))]));
    }
}
