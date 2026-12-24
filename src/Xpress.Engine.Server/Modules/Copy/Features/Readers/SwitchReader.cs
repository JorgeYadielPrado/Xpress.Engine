using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Lo que falta por leer de un disco se lee de otro con lo mismo. Si le falta algo, no cambia nada y dice qué.</summary>
internal sealed class SwitchReader : IEndpoint
{
    /// <param name="Folder">El otro disco, o cualquier carpeta suya por encima de lo que se copia.</param>
    /// <param name="IgnoreDates">Vale aunque los ficheros tengan otra fecha.</param>
    internal sealed record Request(string Folder, bool IgnoreDates = false);

    /// <param name="Files">Cuántas copias se leerán ya del otro.</param>
    /// <param name="Missing">Lo que le falta al otro, dentro de <c>FromFolder</c>.</param>
    internal sealed record Response(bool Switched, string FromFolder, string ToFolder, int Files, long Bytes, IReadOnlyList<string> Missing);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/readers/{id:guid}/switch", HandleAsync)
        .WithName("switchReader").WithSummary("Reads what is left from another disk with the same files.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Guid id, Request request, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        var done = await reader.Data.SwitchToAsync(request.Folder, request.IgnoreDates);
        return new Response(done.Switched, done.FromFolder, done.ToFolder, done.Files, done.Bytes, done.Missing);
    }
}
