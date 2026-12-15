using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Lectores de origen: cambiar, ayudar, paralelo, pausar, continuar y cancelar.</summary>
internal static class ReadersEndpoints
{
    public static IEndpointRouteBuilder MapReadersEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();

        // Cambiar lector: lo pendiente que se lee de un disco pasa a leerse de otro con la misma información.
        app.MapPost("/api/readers/switch", (SwitchReaderRequest request) =>
        {
            var result = engine.Readers[request.Root].SwitchTo(request.To);
            if (result.Switched)
                feed.Note(HostTexts.Plural("NoteReaderSwitched", result.Files, devices.ReaderName(request.Root), devices.ReaderName(request.To), result.ToFolder), "acc");
            return Results.Ok(new SwitchReaderView(
                result.Switched,
                result.Error,
                result.FromFolder,
                result.ToFolder,
                result.Files,
                result.Bytes,
                Missing: result.Missing.Take(500).ToList(),
                MissingCount: result.Missing.Count));
        })
            .Produces<SwitchReaderView>();

        // Cuántos ficheros lee a la vez un lector (como la prioridad: se sube y se baja).
        app.MapPost("/api/readers/parallel", (ReaderParallelRequest request) =>
            Results.Ok(new ReaderParallel(engine.Readers[request.Root].SetParallel(request.Value))))
            .Produces<ReaderParallel>();

        // Ayudar a lector: otro disco con la misma información lee parte de lo pendiente.
        app.MapPost("/api/readers/help", (ReaderHelperRequest request) =>
        {
            var result = engine.Readers[request.Root].AddHelper(request.Folder);
            if (result.Added)
                feed.Note(HostTexts.Format("NoteReaderHelps", devices.ReaderName(request.Folder), devices.ReaderName(request.Root), result.Files), "acc");
            return Results.Ok(result);
        })
            .Produces<ReaderHelperResult>();

        app.MapPost("/api/readers/unhelp", (ReaderHelperRequest request) =>
        {
            if (engine.Readers[request.Root].RemoveHelper(request.Folder))
                feed.Note(HostTexts.Format("NoteReaderNoLongerHelps", devices.ReaderName(request.Folder), devices.ReaderName(request.Root)), "mute");
            return Results.Ok();
        });

        // Pausar, continuar y cancelar un lector: solo lo que se lee de ese disco. Los demás lectores siguen.
        app.MapPost("/api/readers/pause", (ReaderRequest request) =>
        {
            if (engine.Readers[request.Root].Pause())
                feed.Note(HostTexts.Format("NoteReaderPaused", devices.ReaderName(request.Root)), "warn");
            return Results.Ok();
        });

        app.MapPost("/api/readers/resume", (ReaderRequest request) =>
        {
            if (engine.Readers[request.Root].Resume())
                feed.Note(HostTexts.Format("NoteReaderResumed", devices.ReaderName(request.Root)), "ok");
            return Results.Ok();
        });

        app.MapPost("/api/readers/cancel", (ReaderRequest request) =>
        {
            var cancelled = engine.Readers[request.Root].Cancel();
            if (cancelled > 0)
                feed.Note(HostTexts.Plural("NoteReaderCancelled", cancelled, devices.ReaderName(request.Root)), "warn");
            return Results.Ok(new CancelledCount(cancelled));
        })
            .Produces<CancelledCount>();
        return app;
    }
}
