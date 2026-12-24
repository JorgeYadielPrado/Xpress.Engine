using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Favorites;

/// <summary>Le cambia el nombre o el sitio en la lista.</summary>
internal sealed class UpdateFavorite : IEndpoint
{
    /// <param name="Index">Su sitio, desde 0.</param>
    internal sealed record Request(string? Name = null, int? Index = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPatch("/favorites/{id}", HandleAsync)
        .WithName("updateFavorite").WithSummary("Renames a favorite or moves it in the list.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<FavoriteView>> HandleAsync(string id, Request request, FavoriteStore favorites, FavoriteViews views)
    {
        var changed = await favorites.ChangeAsync(id, f => f with { Name = request.Name?.Trim() is { Length: > 0 } name ? name : f.Name }, request.Index);
        if (!changed.Ok)
        {
            return changed.Error;
        }

        return await views.OfAsync(changed.Data);
    }
}
