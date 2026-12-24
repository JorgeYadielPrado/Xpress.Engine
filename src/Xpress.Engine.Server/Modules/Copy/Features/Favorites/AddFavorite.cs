using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Favorites;

/// <summary>Guarda unas rutas que se copian a menudo, o un sitio al que se copia a menudo. El que ya estaba no se repite.</summary>
internal sealed class AddFavorite : IEndpoint
{
    /// <param name="Paths">Lo que se copia. Con rutas, lo demás no se mira.</param>
    /// <param name="Device">El id del dispositivo al que se copia.</param>
    /// <param name="Folder">La carpeta de él; sin ella, el dispositivo entero.</param>
    /// <param name="Name">Sin él, el de lo que se guarda.</param>
    internal sealed record Request(IReadOnlyList<string>? Paths = null, string? Device = null, string? Folder = null, string? Name = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/favorites", HandleAsync)
        .WithName("addFavorite").WithSummary("Saves some paths copied often, or a place copied to often.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<FavoriteView>> HandleAsync(Request request, NewFavorites news, FavoriteStore favorites, FavoriteViews views)
    {
        var favorite = request.Paths is { Count: > 0 } paths ? news.OfPaths(paths, request.Name) : news.OfPlace(request.Device, request.Folder, request.Name);
        if (!favorite.Ok)
        {
            return favorite.Error;
        }

        return await views.OfAsync(await favorites.AddAsync(favorite.Data));
    }
}
