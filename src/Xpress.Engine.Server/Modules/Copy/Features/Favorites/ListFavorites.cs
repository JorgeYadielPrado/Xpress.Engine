using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Favorites;

/// <summary>Los favoritos, en su orden.</summary>
internal sealed class ListFavorites : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/favorites", HandleAsync)
        .WithName("listFavorites").WithSummary("The favorites, in their order.");

    private static async Task<Result<List<FavoriteView>>> HandleAsync(FavoriteStore favorites, FavoriteViews views)
    {
        return await views.OfAsync(favorites.All);
    }
}
