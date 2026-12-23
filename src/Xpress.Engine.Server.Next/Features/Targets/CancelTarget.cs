using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Cancela todo lo que le falta a un destino. Lo ya copiado se queda.</summary>
internal static class CancelTarget
{
    public static void Map(RouteGroupBuilder targets) => targets.MapPost("/{id:int}/cancel", HandleAsync)
        .WithName("cancelTarget").WithSummary("Cancels what a target has left.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<NoContent> HandleAsync(int id, TargetFinder targets)
    {
        (await targets.FindAsync(id)).Cancel();
        return TypedResults.NoContent();
    }
}
