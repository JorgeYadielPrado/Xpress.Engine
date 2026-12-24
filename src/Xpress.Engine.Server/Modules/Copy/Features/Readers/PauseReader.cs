using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>No empieza a leer nada más de un disco de origen. Lo que ya se lee termina.</summary>
internal sealed class PauseReader : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/readers/{id:guid}/pause", HandleAsync)
        .WithName("pauseReader").WithSummary("Stops reading more from a source disk.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(Guid id, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        reader.Data.Pause();
        return Result.Done;
    }
}
