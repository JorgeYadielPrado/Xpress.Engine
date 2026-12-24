using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Cancela lo que falta por leer de un disco de origen, para todos sus destinos.</summary>
internal sealed class CancelReader : IEndpoint
{
    internal sealed record Response(int Cancelled);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/readers/{id:guid}/cancel", HandleAsync)
        .WithName("cancelReader").WithSummary("Cancels what is left to read from a source disk.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(Guid id, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        return new Response(await reader.Data.CancelAsync());
    }
}
