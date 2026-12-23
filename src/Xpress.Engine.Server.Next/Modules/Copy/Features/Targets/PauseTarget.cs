using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Targets;

/// <summary>Pausa un destino: lo que escribe espera en el mismo byte. Los demás siguen.</summary>
internal sealed class PauseTarget : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets/{id:int}/pause", HandleAsync)
        .WithName("pauseTarget").WithSummary("Pauses a target; the others go on.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(int id, TargetFinder targets)
    {
        var target = await targets.FindAsync(id);
        if (!target.Ok) return target.Error;
        target.Data.Pause();
        return Result.Done;
    }
}
