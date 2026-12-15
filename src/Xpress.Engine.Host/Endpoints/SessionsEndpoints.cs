using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Copia sin terminar (apagón, cierre) y sesiones guardadas.</summary>
internal static class SessionsEndpoints
{
    private static string Gone => HostTexts.Get("SessionGone");

    public static IEndpointRouteBuilder MapSessionsEndpoints(this IEndpointRouteBuilder app)
    {
        var sessions = app.ServiceProvider.GetRequiredService<Sessions>();
        var restorer = app.ServiceProvider.GetRequiredService<SessionRestorer>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();

        app.MapGet("/api/recovery", () => sessions.Recovery() is { } r ? Results.Ok(restorer.ViewOf(null, r)) : Results.NoContent())
            .Produces<SessionView>().Produces(StatusCodes.Status204NoContent);

        app.MapPost("/api/recovery/continue", () =>
        {
            if (sessions.Recovery() is not { } r) return Results.BadRequest(HostTexts.Error("NoUnfinishedCopy"));
            if (restorer.Continue(r, HostTexts.Get("UnfinishedResumed")) is { } error) return Results.BadRequest(error);
            sessions.DiscardRecovery();
            return Results.Ok();
        })
            .Done().Fails(StatusCodes.Status400BadRequest);

        app.MapPost("/api/recovery/discard", () =>
        {
            sessions.DiscardRecovery();
            feed.Note(HostTexts.Get("NoteUnfinishedDiscarded"), "warn");
            return Results.Ok();
        });

        app.MapPost("/api/recovery/save", (SaveSessionRequest request) =>
        {
            var error = sessions.SaveRecovery(request.Name, request.Replace ?? false);
            if (error?.Code == "SessionNameExists") return Results.Conflict(error);
            if (error is not null) return Results.BadRequest(error);
            feed.Note(HostTexts.Format("NoteUnfinishedSaved", request.Name!.Trim()), "acc");
            return Results.Ok();
        })
            .Done().Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

        app.MapGet("/api/sessions", () => sessions.Saved().Select(s => restorer.ViewOf(s.Name, s.Session)));

        // Cargar una sesión guardada: se continúa y deja de estar en la lista (ahora es trabajo en curso).
        app.MapPost("/api/sessions/{name}/load", (string name) =>
        {
            if (sessions.Load(name) is not { } session) return Results.NotFound(HostTexts.Error("SessionGone"));
            if (restorer.Continue(session, HostTexts.Format("SessionLoaded", name)) is { } error) return Results.BadRequest(error);
            sessions.Delete(name);
            return Results.Ok();
        })
            .Done().Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

        app.MapDelete("/api/sessions/{name}", (string name) =>
        {
            if (!sessions.Delete(name)) return Results.NotFound(HostTexts.Error("SessionGone"));
            feed.Note(HostTexts.Format("NoteSessionDeleted", name), "warn");
            return Results.Ok();
        })
            .Done().Fails(StatusCodes.Status404NotFound);
        return app;
    }
}
