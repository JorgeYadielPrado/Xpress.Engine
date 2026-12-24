using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Cuántos ficheros se leen a la vez de un disco de origen: de 1 a 5.</summary>
internal sealed class UpdateReader : IEndpoint
{
    internal sealed record Request(int Parallel);

    public void Map(IEndpointRouteBuilder api) => api.MapPatch("/readers/{id:guid}", HandleAsync)
        .WithName("updateReader").WithSummary("How many files are read at once from a source disk: 1 to 5.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(Guid id, Request request, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        reader.Data.SetParallel(request.Parallel);
        return Result.Done;
    }
}
