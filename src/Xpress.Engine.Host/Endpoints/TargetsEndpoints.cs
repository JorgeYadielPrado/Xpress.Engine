using Xpress.Engine.Host.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Destinos: activarlos a mano y sus acciones (pausa, prioridad, abrir…), y la pausa general.</summary>
public static class TargetsEndpoints
{
    public static IEndpointRouteBuilder MapTargetsEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var settings = app.ServiceProvider.GetRequiredService<Settings>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();
        var shell = app.ServiceProvider.GetRequiredService<DesktopShell>();
        var options = app.ServiceProvider.GetRequiredService<XpressEngineHostOptions>();
        var sessions = app.ServiceProvider.GetRequiredService<ExplorerSessions>();

        // Usar un dispositivo como destino a mano (los externos se activan solos; el del equipo, no).
        app.MapPost("/api/targets", (AddTargetRequest request) =>
        {
            var device = devices.Scan().FirstOrDefault(d => d.Root == request.Root);
            if (device is null || !AutoAttach.Available(device, options))
                return Results.BadRequest(new { error = "Ese dispositivo no está disponible." });
            var target = AutoAttach.Activate(engine, settings, device, options);
            return Results.Ok(new { id = target.Id });
        });

        app.MapPost("/api/targets/{id:int}/{action}", (int id, string action, PriorityRequest? body) =>
        {
            var target = engine.FindTarget(id);
            if (target is null) return Results.NotFound();
            // Pausar o seguir a mano manda sobre la pausa del explorador del celular.
            if (action is "pause" or "resume") sessions.Forget(target.Id);
            if (TargetActions.Apply(target, action, body?.Delta)) return Results.Ok();
            // Un celular no es una carpeta de este equipo: abrir sus ficheros sería leer de él.
            if (action is "open" or "launch" && !target.Driver.Capabilities.FileSystem)
                return Results.BadRequest(new { error = "Los ficheros de este dispositivo no se pueden abrir desde aquí." });
            switch (action)
            {
                case "open":
                    // Abrir en el Finder / Explorador (cosa del cliente, no del engine): la raíz, una carpeta o
                    // el fichero señalado dentro de su carpeta.
                    if (!Directory.Exists(target.Root)) return Results.BadRequest(new { error = "La carpeta del dispositivo no está disponible." });
                    if (TargetPaths.Inside(target, body?.Path) is not { } where) return Results.BadRequest(new { error = "Ruta no válida." });
                    shell.Reveal(where);
                    break;
                case "launch":
                    // Abrir un fichero del destino con su aplicación (reproducir un vídeo, ver una foto…).
                    if (TargetPaths.Inside(target, body?.Path) is not { } file || !File.Exists(file)) return Results.BadRequest(new { error = "El fichero ya no existe." });
                    shell.Launch(file);
                    break;
                case "new-session":
                    // Empezar otra sesión en el dispositivo: lo copiado antes deja de contar (sigue en él).
                    try { target.ResetSession(); }
                    catch (InvalidOperationException e) { return Results.BadRequest(new { error = e.Message }); }
                    break;
                default: return Results.BadRequest(new { error = $"Acción desconocida: {action}" });
            }
            return Results.Ok();
        });

        // Pausa general: todo el trabajo de la app. Cada destino pausado a mano sigue así al continuar.
        app.MapPost("/api/pause", () => { engine.Pause(); feed.Note("Todo en pausa", "warn"); return Results.Ok(); });
        app.MapPost("/api/resume", () => { engine.Resume(); feed.Note("Todo continúa", "ok"); return Results.Ok(); });
        return app;
    }
}
