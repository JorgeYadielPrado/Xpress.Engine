using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Crea una carpeta. En un celular ocupado espera a que acabe el fichero; mientras, sale en la lista como que se va a crear.</summary>
internal sealed class CreateFolder : IEndpoint
{
    /// <param name="Parent">Dentro de cuál.</param>
    internal sealed record Request(string Parent, string Name);

    internal sealed record Response(string Path);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/folders", HandleAsync)
        .WithName("createFolder").WithSummary("Creates a folder.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Request request, FileExplorer explorer)
    {
        return new Response(await explorer.CreateFolderAsync(request.Parent, request.Name));
    }
}
