using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Favorites;

/// <summary>Lo quita de la lista. Lo que guarda no se toca.</summary>
internal sealed class RemoveFavorite : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/favorites/{id}", HandleAsync)
        .WithName("removeFavorite").WithSummary("Removes a favorite; what it points to is not touched.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(string id, FavoriteStore favorites, CopyErrors errors)
    {
        if (!await favorites.RemoveAsync(id))
        {
            return errors.FavoriteNotFound;
        }

        return Result.Done;
    }
}
