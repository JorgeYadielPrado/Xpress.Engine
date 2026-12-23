using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Targets;

/// <summary>Añade una carpeta o un disco como destino. Si ya lo era, es el mismo.</summary>
internal static class AddTarget
{
    internal sealed record Request(string Path);

    internal sealed record Response(int Id);

    public static void Map(RouteGroupBuilder targets) => targets.MapPost("/", HandleAsync)
        .WithName("addTarget").WithSummary("Adds a folder or a disk as a target.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Ok<Response>> HandleAsync(Request request, CopyEngine engine) =>
        TypedResults.Ok(new Response((await engine.AddTargetAsync(request.Path)).Id.Value));
}
