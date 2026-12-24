using Xpress.Engine.Index;
using Xpress.Engine.Server.Modules.Index.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Index.Features.Places;

/// <summary>Lo quita del índice. En el disco no se toca nada.</summary>
internal sealed class RemovePlace : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/places/{id}", HandleAsync)
        .WithName("removeIndexPlace").WithSummary("Forgets an indexed disk or folder; nothing on it is touched.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(Guid id, DiskIndex index, IndexErrors errors)
    {
        if (!await index.RemoveAsync(id))
        {
            return errors.PlaceNotFound;
        }

        return Result.Done;
    }
}
