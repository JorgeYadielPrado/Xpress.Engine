using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Lo copiado hoy y su informe en HTML.</summary>
internal static class TodayEndpoints
{
    public static IEndpointRouteBuilder MapTodayEndpoints(this IEndpointRouteBuilder app)
    {
        var shell = app.ServiceProvider.GetRequiredService<DesktopShell>();

        // Lo copiado hoy: totales y cada dispositivo con sus ficheros.
        app.MapGet("/api/today", () => Today.Of(ServerPaths.HistoryDir));

        // El día en un HTML para guardar o enviar: se deja en Descargas y se muestra en el Finder / Explorador.
        app.MapPost("/api/today/export", () =>
        {
            var now = DateTime.Now;
            var day = Today.Of(ServerPaths.HistoryDir);
            try
            {
                var path = Path.Combine(ServerPaths.DownloadsFolder(), $"Xpress Engine {day.Date}.html");
                File.WriteAllText(path, TodayReport.Html(day, now));
                shell.Reveal(path);
                return Results.Ok(new PathResult(path));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return Results.BadRequest(HostTexts.Error("TodaySaveFailed", e.Message));
            }
        })
            .Produces<PathResult>().Fails(StatusCodes.Status400BadRequest);
        return app;
    }
}
