using Xpress.Engine.Server.Next.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Favorites;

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
