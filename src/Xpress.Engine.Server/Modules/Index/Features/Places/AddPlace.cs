using Xpress.Engine.Index;
using Xpress.Engine.Server.Modules.Index.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Index.Features.Places;

/// <summary>Añade un disco (su raíz) o una carpeta. Contesta enseguida: se lee por detrás y se puede buscar mientras.</summary>
internal sealed class AddPlace : IEndpoint
{
    /// <param name="Path">Su ruta completa.</param>
    internal sealed record Request(string Path);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/places", HandleAsync)
        .WithName("addIndexPlace").WithSummary("Indexes a disk or a folder; it is read in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<PlaceInfo>> HandleAsync(Request request, DiskIndex index, IndexErrors errors, CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(request.Path))
        {
            return errors.PlaceNotFolder;
        }

        var added = await index.AddAsync(request.Path, cancel);
        return added.Outcome switch
        {
            AddOutcome.Added => added.Place!,
            AddOutcome.Overlaps => errors.PlaceOverlaps(added.Place!.Path),
            _ => errors.PlaceNotFolder,
        };
    }
}
