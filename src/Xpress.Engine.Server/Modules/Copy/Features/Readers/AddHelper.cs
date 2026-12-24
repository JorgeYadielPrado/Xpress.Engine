using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Otro disco con lo mismo ayuda a leer.</summary>
internal sealed class AddHelper : IEndpoint
{
    /// <param name="Folder">El otro disco, o cualquier carpeta suya por encima de lo que se copia.</param>
    internal sealed record Request(string Folder);

    /// <param name="Volume">Con él se quita.</param>
    /// <param name="Files">Cuántos de los que esperan tiene.</param>
    internal sealed record Response(string Volume, string Folder, int Files, long Bytes);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/readers/{id:guid}/helpers", HandleAsync)
        .WithName("addHelper").WithSummary("Another disk with the same files helps to read.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Guid id, Request request, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        var added = await reader.Data.AddHelperAsync(request.Folder);
        return new Response(added.Helper.Volume, added.Helper.Folder, added.Files, added.Bytes);
    }
}
