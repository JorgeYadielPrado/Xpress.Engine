using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Lista de trabajo de un destino: lo que copia, lo que espera (en orden), lo fallido, lo que no cabe y lo entregado.</summary>
internal static class WorkEndpoints
{
    public static IEndpointRouteBuilder MapWorkEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();

        app.MapGet("/api/targets/{id:int}/work", (int id) =>
            engine.WithTarget(id, t => Results.Ok(t.WorkList.GetItems().Select(w => new WorkItemView(
                w.Id,
                w.Path,
                w.Length,
                State: w.State switch
                {
                    WorkState.Queued => "queued",
                    WorkState.Copying => "copying",
                    WorkState.Done => "done",
                    WorkState.Failed => "failed",
                    WorkState.NoRoom => "noroom",
                    _ => "cancelled",
                },
                w.Written,
                w.First,
                w.Reason)))))
            .Produces<IEnumerable<WorkItemView>>().TargetFails();

        app.MapPost("/api/targets/{id:int}/work/cancel", (int id, WorkRequest request) =>
            engine.WithTarget(id, t =>
            {
                var n = request.Ids.Count(t.WorkList.Cancel);
                if (n > 0) feed.Note(HostTexts.Plural("NoteWorkCancelled", n, devices.NameOf(t.Root)), "warn");
                return Results.Ok(new CancelledCount(n));
            }))
            .Produces<CancelledCount>().TargetFails();

        app.MapPost("/api/targets/{id:int}/work/remove", (int id, WorkRequest request) =>
            engine.WithTarget(id, t =>
            {
                var n = t.WorkList.Remove(request.Ids);
                if (n > 0) feed.Note(HostTexts.Plural("NoteWorkRemoved", n, devices.NameOf(t.Root)), "warn");
                return Results.Ok(new RemovedCount(n));
            }))
            .Produces<RemovedCount>().TargetFails();

        // Lo entregado que no se puede borrar (desconectado): sale de la lista sin tocar el dispositivo.
        app.MapPost("/api/targets/{id:int}/work/forget", (int id, ExplorerRequest request) =>
            engine.WithTarget(id, t =>
            {
                var n = t.ForgetDelivered(request.Paths ?? []);
                if (n > 0) feed.Note(HostTexts.Plural("NoteWorkForgotten", n, devices.NameOf(t.Root)), "warn");
                return Results.Ok(new ForgottenCount(n));
            }))
            .Produces<ForgottenCount>().TargetFails();

        // «No caben»: encolar otra vez (los elegidos, o todos sin ids) y vaciar la lista.
        app.MapPost("/api/targets/{id:int}/work/requeue", (int id, WorkRequest? request) =>
            engine.WithTarget(id, t =>
            {
                var ids = request?.Ids is { Length: > 0 } chosen ? chosen : null;
                var n = ids?.Length ?? t.WorkList.GetNoRoom().Count;
                var job = t.WorkList.RequeueNoRoom(ids);
                if (job is not null) feed.Note(HostTexts.Format("NoteNoRoomRequeued", devices.NameOf(t.Root)), "acc");
                return Results.Ok(new RequeuedCount(job is null ? 0 : n, job?.Id));
            }))
            .Produces<RequeuedCount>().TargetFails();

        app.MapPost("/api/targets/{id:int}/work/clear-noroom", (int id) =>
            engine.WithTarget(id, t =>
            {
                var n = t.WorkList.ClearNoRoom();
                if (n > 0) feed.Note(HostTexts.Plural("NoteNoRoomCleared", n, devices.NameOf(t.Root)), "warn");
                return Results.Ok(new ClearedCount(n));
            }))
            .Produces<ClearedCount>().TargetFails();

        app.MapPost("/api/targets/{id:int}/work/first", (int id, WorkRequest request) =>
            engine.WithTarget(id, t =>
            {
                // En el orden en que se eligieron: el primero de la selección se copia primero.
                var n = request.Ids.Count(t.WorkList.CopyFirst);
                if (n > 0) feed.Note(HostTexts.Plural("NoteCopyFirst", n, devices.NameOf(t.Root)), "acc");
                return Results.Ok(new FirstCount(n));
            }))
            .Produces<FirstCount>().TargetFails();
        return app;
    }
}
