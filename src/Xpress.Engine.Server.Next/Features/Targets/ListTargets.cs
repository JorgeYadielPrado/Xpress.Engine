using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Los destinos que hay, y cómo va cada uno.</summary>
internal static class ListTargets
{
    /// <param name="Root">Dónde está.</param>
    /// <param name="Name">El nombre que se le puso, si se le puso.</param>
    /// <param name="Free">Lo que le queda libre; no viene si no se sabe.</param>
    internal sealed record Response(int Id, string Root, string? Name, bool IsConnected, bool IsPaused, int Files, int FilesDone, double Percent, long? Free);

    public static void Map(RouteGroupBuilder targets) => targets.MapGet("/", HandleAsync)
        .WithName("listTargets").WithSummary("The targets and how each one is going.");

    private static async Task<Ok<List<Response>>> HandleAsync(CopyEngine engine) =>
        TypedResults.Ok((await engine.SnapshotAsync()).Targets.Select(ToResponse).ToList());

    private static Response ToResponse(TargetSnapshot t) =>
        new(t.Id.Value, t.Root, t.Alias, t.IsConnected, t.IsPaused, t.Files.FilesTotal, t.Files.FilesDone, t.Percent, t.Room.Free);
}
