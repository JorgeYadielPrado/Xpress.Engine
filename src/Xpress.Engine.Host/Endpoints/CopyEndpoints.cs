using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Tiradas (copiar, diferencias, espejo, sincronizar), su vista previa y clonar listas.</summary>
internal static class CopyEndpoints
{
    public static IEndpointRouteBuilder MapCopyEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();
        var jobs = app.ServiceProvider.GetRequiredService<JobRegistry>();
        var resolver = app.ServiceProvider.GetRequiredService<CopyRequestResolver>();
        var favorites = app.ServiceProvider.GetRequiredService<FavoriteService>();

        // Tirar rutas: vuelve al instante; el engine recorre, encola y reparte.
        // «mode»: copy (por defecto), differences, mirror o sync: dejar el destino igual que lo tirado.
        app.MapPost("/api/copy", (CopyRequest request) =>
        {
            if (resolver.Resolve(request, out var error) is not { } copy) return Results.BadRequest(error);
            var job = engine.Copy(copy.Paths, copy.Targets, copy.Options);
            jobs.Add(job);
            favorites.Record(request, copy);
            var how = copy.Options.Mode switch
            {
                CopyMode.Differences => HostTexts.Get("CopyModeDifferences"),
                CopyMode.Mirror => HostTexts.Get("CopyModeMirror"),
                CopyMode.Sync => HostTexts.Get("CopyModeSync"),
                _ => copy.Options.OnlyFiles ? HostTexts.Get("CopyModeOnlyFiles") : "",
            };
            feed.Note(HostTexts.Plural("NoteCopyStarted", copy.Targets.Count, Format.Describe(copy.Paths), how), "acc");
            return Results.Ok(new JobStarted(job.Id));
        })
            .Produces<JobStarted>().Fails(StatusCodes.Status400BadRequest);

        // Lo que haría una tirada en cada destino, sin tocar nada: para confirmar antes de borrar.
        app.MapPost("/api/copy/preview", (CopyRequest request) =>
        {
            if (resolver.Resolve(request, out var error) is not { } copy) return Results.BadRequest(error);
            try
            {
                var plans = engine.PlanSync(copy.Paths, copy.Targets, copy.Options);
                return Results.Ok(plans.Select(p => new SyncPreview(
                    p.TargetId,
                    Name: devices.DeviceOf(p.Root)?.Name ?? Path.GetFileName(Path.TrimEndingDirectorySeparator(p.Root)),
                    p.Refused,
                    p.Scopes,
                    Delete: p.Delete.Take(200),
                    DeleteCount: p.Delete.Count,
                    p.DeleteBytes,
                    MoveCount: p.Move.Count,
                    CopyCount: p.Copy.Count,
                    p.CopyBytes)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(HostError.From(e));
            }
        })
            .Produces<IEnumerable<SyncPreview>>().Fails(StatusCodes.Status400BadRequest);

        // Clonar lista: los destinos reciben lo que tiene «fromId», en la misma ruta, leído de los originales.
        app.MapPost("/api/clone", (CloneRequest request) =>
        {
            var from = engine.FindTarget(request.FromId);
            if (from is null) return Results.BadRequest(HostTexts.Error("CloneSourceMissing"));
            var to = engine.Targets.Where(t => request.ToIds?.Contains(t.Id) == true && t != from).ToList();
            if (to.Count == 0) return Results.BadRequest(HostTexts.Error("CloneNoTargets"));
            try
            {
                var job = engine.Clone(from, to);
                jobs.Add(job);
                feed.Note(HostTexts.Plural("NoteCloned", to.Count, devices.DeviceOf(from.Root)?.Name ?? from.Root), "acc");
                return Results.Ok(new JobStarted(job.Id));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(HostError.From(e));
            }
        })
            .Produces<JobStarted>().Fails(StatusCodes.Status400BadRequest);
        return app;
    }
}
