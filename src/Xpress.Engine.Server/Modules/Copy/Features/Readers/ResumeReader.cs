using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Vuelve a leer de un disco de origen.</summary>
internal sealed class ResumeReader : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/readers/{id:guid}/resume", HandleAsync)
        .WithName("resumeReader").WithSummary("Reads from a source disk again.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(Guid id, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        reader.Data.Resume();
        return Result.Done;
    }
}
