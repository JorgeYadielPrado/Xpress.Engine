using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Favorites;

/// <summary>Copia lo que guarda a unos destinos, o unas rutas al sitio que guarda. Cada destino recibe solo lo que le falta.</summary>
internal sealed class CopyFavorite : IEndpoint
{
    /// <param name="Targets">A dónde, si guarda lo que se copia.</param>
    /// <param name="Paths">Qué, si guarda un sitio.</param>
    internal sealed record Request(IReadOnlyList<int>? Targets = null, IReadOnlyList<string>? Paths = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/favorites/{id}/copy", HandleAsync)
        .WithName("copyFavorite").WithSummary("Copies what a favorite keeps, or copies some paths to the place it keeps.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<CopyStarted>> HandleAsync(string id, Request request, FavoriteStore favorites, SeenDevices devices, DeviceTargets places, DropStarter starter)
    {
        var found = favorites.Find(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        var drop = new CopyRequest(found.Data.Paths, request.Targets ?? []);
        if (found.Data.Device is { } place)
        {
            var device = devices.Find(place);
            if (!device.Ok)
            {
                return device.Error;
            }

            drop = new CopyRequest(request.Paths ?? [], [(await places.OfAsync(device.Data)).Value], Into: found.Data.Folder);
        }
        var started = await starter.StartAsync(drop);
        if (started.Ok)
        {
            await favorites.ChangeAsync(id, f => f with { LastUsed = DateTime.UtcNow });
        }

        return started;
    }
}
