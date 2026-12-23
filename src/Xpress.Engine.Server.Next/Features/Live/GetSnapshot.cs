using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Features.Live;

/// <summary>La foto una vez, para quien no quiera el canal.</summary>
internal static class GetSnapshot
{
    public static void Map(RouteGroupBuilder live) => live.MapGet("/snapshot", HandleAsync)
        .WithName("getSnapshot").WithSummary("How everything is right now.");

    private static async Task<Ok<SnapshotView>> HandleAsync(CopyEngine engine) => TypedResults.Ok(await SnapshotView.TakeAsync(engine));
}
