using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Abre un fichero con su aplicación o una carpeta en el Finder o el Explorador, o lo enseña señalado en la suya. Lo de un celular no se puede: no es una carpeta de este equipo.</summary>
internal sealed class OpenPath : IEndpoint
{
    /// <param name="Reveal">Enseñarlo en su carpeta en vez de abrirlo.</param>
    internal sealed record Request(string Path, bool Reveal = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/open", HandleAsync)
        .WithName("openPath").WithSummary("Opens a file or folder with this computer, or shows it in its folder.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static Task<Result> HandleAsync(Request request, CopyErrors errors)
    {
        if (!Path.IsPathFullyQualified(request.Path) || !Path.Exists(request.Path))
        {
            return Task.FromResult<Result>(errors.PathNotFound);
        }

        if (request.Reveal)
        {
            Desktop.Reveal(request.Path);
        }
        else
        {
            Desktop.Open(request.Path);
        }

        return Task.FromResult<Result>(Result.Done);
    }
}
