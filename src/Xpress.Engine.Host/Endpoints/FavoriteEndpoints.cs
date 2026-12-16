using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Favoritos (lo que se copia a menudo, o a dónde) y las tiradas recientes.</summary>
internal static class FavoriteEndpoints
{
    public static IEndpointRouteBuilder MapFavoriteEndpoints(this IEndpointRouteBuilder app)
    {
        var service = app.ServiceProvider.GetRequiredService<FavoriteService>();
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();
        var jobs = app.ServiceProvider.GetRequiredService<JobRegistry>();

        app.MapGet("/api/favorites", () => service.List());

        app.MapPost("/api/favorites", (FavoriteRequest request) =>
        {
            if (service.Add(request, out var error) is not { } added) return Results.BadRequest(error);
            feed.Note(HostTexts.Format("NoteFavoriteAdded", added.Name), "acc");
            return Results.Ok(added);
        })
            .Produces<FavoriteView>().Fails(StatusCodes.Status400BadRequest);

        app.MapPatch("/api/favorites/{id}", (string id, FavoriteUpdate update) =>
            service.Update(id, update) is { } changed ? Results.Ok(changed) : Results.NotFound(HostTexts.Error("FavoriteGone")))
            .Produces<FavoriteView>().Fails(StatusCodes.Status404NotFound);

        app.MapDelete("/api/favorites/{id}", (string id) =>
            service.Delete(id) ? Results.Ok() : Results.NotFound(HostTexts.Error("FavoriteGone")))
            .Done().Fails(StatusCodes.Status404NotFound);

        // Copiar con un favorito: una tirada normal en modo copiar (nunca borra; lo idéntico se salta).
        app.MapPost("/api/favorites/{id}/copy", (string id, FavoriteCopyRequest body) =>
        {
            if (service.Resolve(id, body, out var error, out var notFound) is not { } resolved)
                return notFound ? Results.NotFound(error) : Results.BadRequest(error);
            var (request, copy) = resolved;
            var job = engine.Copy(copy.Paths, copy.Targets, copy.Options);
            jobs.Add(job);
            service.Used(id);
            service.Record(request, copy);
            feed.Note(HostTexts.Plural("NoteCopyStarted", copy.Targets.Count, Format.Describe(copy.Paths), ""), "acc");
            return Results.Ok(new JobStarted(job.Id));
        })
            .Produces<JobStarted>().Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

        // Lo que copiaría en cada destino, sin tocar nada: solo lo que falta o cambió.
        app.MapPost("/api/favorites/{id}/preview", (string id, FavoriteCopyRequest body) =>
        {
            if (service.Resolve(id, body, out var error, out var notFound) is not { } resolved)
                return notFound ? Results.NotFound(error) : Results.BadRequest(error);
            var copy = resolved.Copy;
            try
            {
                var plans = engine.PlanSync(copy.Paths, copy.Targets, copy.Options);
                return Results.Ok(plans.Select(p => new SyncPreview(
                    p.TargetId,
                    Name: devices.NameOf(p.Root),
                    p.Refused,
                    p.Scopes,
                    Delete: [],
                    DeleteCount: 0,
                    DeleteBytes: 0,
                    MoveCount: 0,
                    CopyCount: p.Copy.Count,
                    p.CopyBytes)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(HostError.From(e));
            }
        })
            .Produces<IEnumerable<SyncPreview>>().Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

        // Las últimas tiradas (la más nueva primero), para repetirlas o guardarlas como favorito.
        app.MapGet("/api/recent", (int? limit) => service.Recent(limit ?? 20));

        app.MapDelete("/api/recent/{id}", (string id) =>
            service.DeleteRecent(id) ? Results.Ok() : Results.NotFound(HostTexts.Error("RecentGone")))
            .Done().Fails(StatusCodes.Status404NotFound);
        return app;
    }
}
