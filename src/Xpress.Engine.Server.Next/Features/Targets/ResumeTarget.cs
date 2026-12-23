using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Un destino en pausa sigue por donde iba.</summary>
internal static class ResumeTarget
{
    public static void Map(RouteGroupBuilder targets) => targets.MapPost("/{id:int}/resume", HandleAsync)
        .WithName("resumeTarget").WithSummary("Resumes a paused target.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<NoContent> HandleAsync(int id, TargetFinder targets)
    {
        (await targets.FindAsync(id)).Resume();
        return TypedResults.NoContent();
    }
}
