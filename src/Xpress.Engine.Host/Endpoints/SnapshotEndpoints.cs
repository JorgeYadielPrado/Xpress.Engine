using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>La foto del estado y los eventos del registro.</summary>
internal static class SnapshotEndpoints
{
    public static IEndpointRouteBuilder MapSnapshotEndpoints(this IEndpointRouteBuilder app)
    {
        var snapshots = app.ServiceProvider.GetRequiredService<SnapshotBuilder>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();
        var exporter = app.ServiceProvider.GetRequiredService<LogExporter>();
        var shell = app.ServiceProvider.GetRequiredService<DesktopShell>();

        // Foto del estado para pintar la interfaz.
        app.MapGet("/api/snapshot", () => snapshots.Build());

        app.MapGet("/api/events", (long? after) => feed.Since(after ?? 0));

        // Exportar el registro para enviarlo si hay problemas; se muestra en el Finder / Explorador.
        app.MapPost("/api/log/export", async () =>
        {
            try
            {
                await feed.FlushAsync();   // lo último anotado, también en el fichero
                var path = exporter.Export();
                shell.Reveal(path);
                return Results.Ok(new PathResult(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(HostTexts.Error("LogSaveFailed", e.Message));
            }
        })
            .Produces<PathResult>().Fails(StatusCodes.Status400BadRequest);

        // La carpeta del registro en el Finder / Explorador, con el fichero de hoy señalado.
        app.MapPost("/api/log/open", async () =>
        {
            try
            {
                await feed.FlushAsync();
                var today = feed.FileOf(DateOnly.FromDateTime(DateTime.Now));
                if (today is null) return Results.BadRequest(HostTexts.Error("LogNotOnDisk"));
                Directory.CreateDirectory(Path.GetDirectoryName(today)!);
                shell.Reveal(File.Exists(today) ? today : Path.GetDirectoryName(today)!);
                return Results.Ok(new PathResult(today));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                return Results.BadRequest(HostTexts.Error("LogFolderOpenFailed", e.Message));
            }
        })
            .Produces<PathResult>().Fails(StatusCodes.Status400BadRequest);
        return app;
    }
}
