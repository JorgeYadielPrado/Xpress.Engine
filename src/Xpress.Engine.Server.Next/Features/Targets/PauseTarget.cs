using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Pausa un destino: lo que escribe espera en el mismo byte. Los demás siguen.</summary>
internal static class PauseTarget
{
    public static void Map(RouteGroupBuilder targets) => targets.MapPost("/{id:int}/pause", HandleAsync)
        .WithName("pauseTarget").WithSummary("Pauses a target; the others go on.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<NoContent> HandleAsync(int id, TargetFinder targets)
    {
        (await targets.FindAsync(id)).Pause();
        return TypedResults.NoContent();
    }
}
