using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Los destinos que hay, y cómo va cada uno.</summary>
internal static class ListTargets
{
    public static void Map(RouteGroupBuilder targets) => targets.MapGet("/", HandleAsync)
        .WithName("listTargets").WithSummary("The targets and how each one is going.");

    private static async Task<Ok<List<TargetView>>> HandleAsync(CopyEngine engine) =>
        TypedResults.Ok((await engine.SnapshotAsync()).Targets.Select(TargetView.Of).ToList());
}
