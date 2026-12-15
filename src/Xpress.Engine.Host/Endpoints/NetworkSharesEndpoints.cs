using Microsoft.Extensions.DependencyInjection;
using Xpress.Engine.Devices;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Carpetas de red registradas a mano: salen como dispositivos de red mientras responden.</summary>
internal static class NetworkSharesEndpoints
{
    public static IEndpointRouteBuilder MapNetworkSharesEndpoints(this IEndpointRouteBuilder app)
    {
        var settings = app.ServiceProvider.GetRequiredService<Settings>();
        var shares = app.ServiceProvider.GetRequiredService<NetworkShareProvider>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();

        app.MapGet("/api/network-shares", () => shares.Status());

        app.MapPost("/api/network-shares", (NetworkShareRequest request) =>
        {
            if (settings.AddNetworkShare(request.Path) is { } error) return Results.BadRequest(error);
            feed.Note(HostTexts.Format("NoteShareAdded", request.Path!.Trim()), "acc");
            // La primera revisión va por detrás: sale en Dispositivos en cuanto responda.
            _ = shares.List();
            devices.Invalidate();
            return Results.Ok(shares.Status());
        })
            .Produces<IReadOnlyList<NetworkShareStatus>>().Fails(StatusCodes.Status400BadRequest);

        app.MapDelete("/api/network-shares", (string path) =>
        {
            if (!settings.RemoveNetworkShare(path)) return Results.NotFound(HostTexts.Error("ShareNotRegistered"));
            feed.Note(HostTexts.Format("NoteShareRemoved", path), "acc");
            devices.Invalidate();
            return Results.Ok(shares.Status());
        })
            .Produces<IReadOnlyList<NetworkShareStatus>>().Fails(StatusCodes.Status404NotFound);
        return app;
    }
}
