using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Copies;

/// <summary>Añade rutas a una copia que sigue en marcha: a los mismos destinos y con las mismas opciones.</summary>
internal sealed class AddPaths : IEndpoint
{
    internal sealed record Request(IReadOnlyList<string> Paths);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/copies/{id:long}/paths", HandleAsync)
        .WithName("addPaths").WithSummary("Adds paths to a copy in progress.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result> HandleAsync(long id, Request request, RunningCopies running)
    {
        var copy = running.Find(id);
        if (!copy.Ok) return copy.Error;
        await copy.Data.AddAsync(request.Paths);
        return Result.Done;
    }
}
