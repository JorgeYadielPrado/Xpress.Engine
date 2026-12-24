using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Targets;

/// <summary>Empieza de cero en un destino: lo copiado antes deja de contar, pero sigue en él.</summary>
internal sealed class StartSession : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/new-session", HandleAsync)
        .WithName("startSession").WithSummary("Starts over in a target: what was copied stays there but no longer counts.")
        .Fails(StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok)
        {
            return target.Error;
        }

        await target.Data.ResetSessionAsync();
        return Result.Done;
    }
}
