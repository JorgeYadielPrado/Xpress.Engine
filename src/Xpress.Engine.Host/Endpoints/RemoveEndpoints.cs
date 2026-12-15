using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>
/// Quitar tirando (Ctrl al soltar): lo contrario de una tirada. Solo se quitan los ficheros que son
/// el mismo que se tira; lo distinto se deja.
/// </summary>
internal static class RemoveEndpoints
{
    public static IEndpointRouteBuilder MapRemoveEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var resolver = app.ServiceProvider.GetRequiredService<CopyRequestResolver>();
        var deletes = app.ServiceProvider.GetRequiredService<DeleteService>();

        // Lo que se quitaría de cada destino, sin tocar nada, para confirmar.
        app.MapPost("/api/remove/preview", (CopyRequest request) =>
        {
            if (resolver.Resolve(request, out var error) is not { } copy) return Results.BadRequest(error);
            try
            {
                return Results.Ok(engine.PlanRemoval(copy.Paths, copy.Targets, copy.Options).Select(p => new RemovePreview(
                    p.TargetId,
                    Name: devices.NameOf(p.Root),
                    Refused: p.Refused ?? (devices.DeviceOf(p.Root) is { CanDelete: false } ? HostTexts.Get("DeleteNotAllowed") : null),
                    RemoveCount: p.Remove.Count,
                    p.RemoveBytes,
                    DifferentCount: p.Different.Count,
                    Different: p.Different.Take(50).Select(f => f.Path),
                    p.Missing,
                    InWork: p.InWork.Count)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(HostError.From(e));
            }
        })
            .Produces<IEnumerable<RemovePreview>>().Fails(StatusCodes.Status400BadRequest);

        // Vuelve a calcular lo que se quita (el disco pudo cambiar desde la confirmación) y lo quita en
        // segundo plano, destino a destino; el resultado va al feed.
        app.MapPost("/api/remove", (CopyRequest request) =>
        {
            if (resolver.Resolve(request, out var error) is not { } copy) return Results.BadRequest(error);
            IReadOnlyList<RemovalPlan> plans;
            try { plans = engine.PlanRemoval(copy.Paths, copy.Targets, copy.Options); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(HostError.From(e));
            }
            return Results.Ok(new RemovalStarted(deletes.StartRemoval(plans, copy.Targets)));
        })
            .Produces<RemovalStarted>().Fails(StatusCodes.Status400BadRequest);
        return app;
    }
}
