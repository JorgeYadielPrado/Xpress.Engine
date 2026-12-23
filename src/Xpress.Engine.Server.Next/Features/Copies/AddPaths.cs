using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Copies;

/// <summary>Añade rutas a una copia que sigue en marcha: a los mismos destinos y con las mismas opciones.</summary>
internal static class AddPaths
{
    internal sealed record Request(IReadOnlyList<string> Paths);

    public static void Map(RouteGroupBuilder copies) => copies.MapPost("/{id:long}/paths", HandleAsync)
        .WithName("addPaths").WithSummary("Adds paths to a copy in progress.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<NoContent> HandleAsync(long id, Request request, RunningCopies running)
    {
        await running.Find(id).AddAsync(request.Paths);
        return TypedResults.NoContent();
    }
}
