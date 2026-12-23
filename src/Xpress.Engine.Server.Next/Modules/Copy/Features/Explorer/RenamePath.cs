using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Cambia el nombre de un fichero o una carpeta. En un celular ocupado espera, como al crear una carpeta.</summary>
internal sealed class RenamePath : IEndpoint
{
    internal sealed record Request(string Path, string Name);

    /// <param name="Path">Su ruta nueva.</param>
    internal sealed record Response(string Path);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/rename", HandleAsync)
        .WithName("renamePath").WithSummary("Renames a file or a folder.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Request request, FileExplorer explorer)
    {
        return new Response(await explorer.RenameAsync(request.Path, request.Name));
    }
}
