using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Deja al lado de algo un txt vacío con su nombre. Si ya hay uno, no lo toca.</summary>
internal sealed class CreateNote : IEndpoint
{
    /// <param name="Path">Al lado de qué. Puede no estar ya.</param>
    internal sealed record Request(string Path);

    internal sealed record Response(string Path);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/notes", HandleAsync)
        .WithName("createNote").WithSummary("Leaves next to something an empty text file with its name.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Request request, FileExplorer explorer)
    {
        return new Response(await explorer.CreateNoteAsync(request.Path));
    }
}
