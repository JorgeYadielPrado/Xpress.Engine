using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>
/// Explorador interno: la carpeta con el estado de cada fichero, buscar, carpeta nueva, renombrar y
/// borrar. El engine se niega a tocar lo que se está copiando, la raíz del dispositivo o algo fuera de él.
/// </summary>
internal static class ExplorerEndpoints
{
    public static IEndpointRouteBuilder MapExplorerEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var devices = app.ServiceProvider.GetRequiredService<DeviceCatalog>();
        var feed = app.ServiceProvider.GetRequiredService<EventFeed>();
        var watches = app.ServiceProvider.GetRequiredService<FolderWatches>();
        var deletes = app.ServiceProvider.GetRequiredService<DeleteService>();
        var sessions = app.ServiceProvider.GetRequiredService<ExplorerSessions>();

        // Abrir y cerrar el explorador. En un celular, la copia se para entre ficheros mientras está
        // abierto (ExplorerSessions); en un disco no cambia nada.
        app.MapPost("/api/targets/{id:int}/explore", (int id) =>
        {
            var target = engine.FindTarget(id);
            if (target is null) return Results.NotFound();
            return Results.Ok(new ExploreOpened(sessions.Open(target)));
        })
            .Produces<ExploreOpened>().NoTarget();
        app.MapDelete("/api/targets/{id:int}/explore", (int id) =>
        {
            var target = engine.FindTarget(id);
            if (target is null) return Results.NotFound();
            sessions.Close(target);
            return Results.Ok();
        })
            .Done().NoTarget();

        app.MapGet("/api/targets/{id:int}/browse", (int id, string? path, bool? all) =>
            engine.WithTarget(id, t =>
            {
                // La versión se lee antes de leer la carpeta: lo que cambie mientras tanto se verá en la siguiente.
                sessions.Touch(t);
                var watch = watches.Of(t, path ?? "", create: true);
                var version = watch?.Version ?? -1;
                var listing = t.Explorer.Browse(path ?? "", showSkipped: all == true);
                return Results.Ok(new FolderListingView(
                    version,
                    Watching: watch?.IsWatching == true,
                    listing.FromCache,
                    listing.AsOf,
                    listing.Folder,
                    listing.Free,
                    listing.Total,
                    listing.HiddenCount,
                    Entries: WithPending(listing, deletes.PendingOf(t.Id))));
            }))
            .Produces<FolderListingView>().TargetFails();

        // ¿Cambió la carpeta desde la versión que tiene la interfaz? No toca el disco.
        app.MapGet("/api/targets/{id:int}/changed", (int id, string? path, long? since) =>
        {
            var target = engine.FindTarget(id);
            if (target is null) return Results.NotFound();
            sessions.Touch(target);
            var watch = watches.Of(target, path ?? "", create: false);
            if (watch is null || !watch.IsWatching) return Results.Ok(new FolderChanged(-1, Changed: true, Watching: false));
            return Results.Ok(new FolderChanged(watch.Version, watch.Version != since, Watching: true));
        })
            .Produces<FolderChanged>().NoTarget();

        // Buscar por nombre en la carpeta y todo lo de dentro. Recorre el dispositivo fuera del hilo de
        // peticiones y se corta si la interfaz deja de esperar (escribió otra cosa o cerró la búsqueda).
        app.MapGet("/api/targets/{id:int}/search", (int id, string? q, string? path, int? limit, bool? all, CancellationToken ct) =>
            Task.Run(() => engine.WithTarget(id, t =>
            {
                var result = t.Explorer.Search(q ?? "", path ?? "", limit ?? 500, ct, showSkipped: all == true);
                return Results.Ok(new SearchView(result.Truncated, result.Entries.Select(EntryJson)));
            }), ct).ContinueWith(task => task.IsCanceled || task.Exception?.InnerException is OperationCanceledException
                ? Results.StatusCode(499) : task.Result, TaskScheduler.Default))
            .Produces<SearchView>().TargetFails();

        // En un disco se hace en el momento. En lo que no es una carpeta de este equipo (un celular) va
        // por la cola del destino: si tarda (termina un fichero), queda pendiente y sigue detrás.
        app.MapPost("/api/targets/{id:int}/folder", async (int id, ExplorerRequest request) =>
        {
            var t = engine.FindTarget(id);
            if (t is null) return Results.NotFound();
            var (folder, name) = (request.Path ?? "", request.Name ?? "");
            if (t.Driver.Capabilities.FileSystem)
                return engine.WithTarget(id, t => Results.Ok(new EditResult(t.Explorer.CreateFolder(folder, name))));
            var where = folder.Length == 0 ? name : folder.TrimEnd('/', '\\') + "/" + name;
            // Con el nombre que tenga al llegar su turno: si se renombra mientras espera, se crea ya con ese.
            var edit = new PendingEdit("create", where, name);
            return Outcome(await deletes.EditAsync(t, edit, () => new EditResult(t.Explorer.CreateFolder(folder, edit.Name ?? name))));
        })
            .Produces<EditResult>().TargetFails();

        app.MapPost("/api/targets/{id:int}/rename", async (int id, ExplorerRequest request) =>
        {
            var t = engine.FindTarget(id);
            if (t is null) return Results.NotFound();
            var (from, name) = (request.Path ?? "", request.Name ?? "");
            string Note(string to) => HostTexts.Format("NoteRenamed", from, Path.GetFileName(to));
            if (t.Driver.Capabilities.FileSystem)
                return engine.WithTarget(id, t =>
                {
                    var to = t.Explorer.Rename(from, name);
                    feed.Note(HostTexts.Format("NoteDeviceText", devices.NameOf(t.Root), Note(to)), "acc");
                    return Results.Ok(new EditResult(to));
                });
            // Una carpeta que aún espera para crearse se crea ya con el nombre nuevo.
            if (deletes.RenamePending(t, from, name) is { } renamed) return Results.Ok(new EditResult(renamed, Pending: true));
            return Outcome(await deletes.EditAsync(t, new PendingEdit("rename", from, name),
                () => new EditResult(t.Explorer.Rename(from, name)), r => Note(((EditResult)r).Path!)));
        })
            .Produces<EditResult>().TargetFails();

        // Borrar. Si no acaba enseguida, sigue en segundo plano y el resultado llega al feed.
        // Cancela el borrado en curso de ese destino y los que esperan detrás.
        // Desde el clic derecho: la carpeta deja de indexarse (y de verse, si su tipo oculta) en todos
        // los dispositivos de su tipo, o vuelve. Es la misma lista que Ajustes › Indexado.
        var settings = app.ServiceProvider.GetRequiredService<Settings>();
        app.MapPost("/api/targets/{id:int}/index-skip", (int id, IndexSkipRequest request) =>
        {
            var t = engine.FindTarget(id);
            if (t is null) return Results.NotFound();
            var kind = devices.DeviceOf(t.Root)?.Kind ?? "external";
            var paths = request.Paths ?? [];
            var count = settings.ChangeSkip(kind, paths, request.Skip);
            IndexDepths.ApplyAll(engine, settings, devices.Scan());
            devices.Invalidate();
            if (count > 0)
            {
                var names = string.Join(", ", paths.Select(p => Path.GetFileName(p.TrimEnd('/', '\\'))));
                var where = HostTexts.Get(kind switch { "cell" => "KindPluralCell", "memory" => "KindPluralMemory", _ => "KindPluralDisk" });
                var key = !request.Skip ? "NoteSkipBack" : settings.HideSkipFor(kind) ? "NoteSkipHidden" : "NoteSkipOnly";
                feed.Note(HostTexts.Format(key, names, where), "acc");
            }
            return Results.Ok(new IndexSkipResult(kind, count, settings.HideSkipFor(kind)));
        })
            .Produces<IndexSkipResult>().NoTarget();

        app.MapPost("/api/targets/{id:int}/delete/cancel", (int id) =>
            engine.FindTarget(id) is null ? Results.NotFound() : Results.Ok(new DeleteCancelled(deletes.Cancel(id))))
            .Produces<DeleteCancelled>().NoTarget();

        app.MapPost("/api/targets/{id:int}/delete", async (int id, ExplorerRequest request) =>
        {
            var t = engine.FindTarget(id);
            if (t is null) return Results.NotFound();
            var outcome = await deletes.DeleteAsync(t, request.Paths ?? [], request.Path);
            return outcome.Error is { } error ? Results.BadRequest(error) : Results.Ok(outcome.Result);
        })
            .Produces<DeleteResultView>().NoTarget().Fails(StatusCodes.Status400BadRequest);
        return app;
    }

    private static IResult Outcome(DeleteOutcome outcome) =>
        outcome.Error is { } error ? Results.BadRequest(error) : Results.Ok(outcome.Result);

    private static BrowseEntryView EntryJson(BrowseEntry e) => EntryJson(e, null, null);

    /// <param name="edit">Lo que espera su turno sobre esta entrada: create, rename o delete.</param>
    /// <param name="newName">Al renombrar, el nombre que tendrá.</param>
    private static BrowseEntryView EntryJson(BrowseEntry e, string? edit, string? newName) => new(
        e.Name, e.Path, e.IsFolder, e.Length,
        Modified: e.LastWriteUtc == default || e.LastWriteUtc == DateTime.MinValue ? null : e.LastWriteUtc,
        State: e.State.ToString().ToLowerInvariant(),
        e.Progress, e.Pending, e.Failed, e.Items, e.Size,
        Skipped: e.Skipped ? true : null,
        Edit: edit,
        NewName: newName);

    /// <summary>
    /// Las entradas con lo que espera su turno encima: lo que se va a borrar o renombrar, marcado, y
    /// las carpetas por crear de esta carpeta, ya en la lista.
    /// </summary>
    private static IEnumerable<BrowseEntryView> WithPending(FolderListing listing, IReadOnlyList<PendingEdit> pending)
    {
        static string Norm(string p) => p.Replace('\\', '/').Trim('/');
        if (pending.Count == 0) return listing.Entries.Select(EntryJson);
        var byPath = new Dictionary<string, PendingEdit>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in pending) byPath[Norm(p.Path)] = p;
        var result = listing.Entries
            .Select(e => byPath.TryGetValue(Norm(e.Path), out var p) && p.Kind != "create"
                ? EntryJson(e, p.Kind, p.Name) : EntryJson(e))
            .ToList();
        var folder = Norm(listing.Folder);
        foreach (var p in pending.Where(p => p.Kind == "create"))
        {
            var path = Norm(p.Path);
            var cut = path.LastIndexOf('/');
            var parent = cut < 0 ? "" : path[..cut];
            if (!string.Equals(parent, folder, StringComparison.OrdinalIgnoreCase)) continue;
            if (listing.Entries.Any(e => string.Equals(Norm(e.Path), path, StringComparison.OrdinalIgnoreCase))) continue;
            result.Insert(0, EntryJson(new BrowseEntry(p.Name ?? path[(cut + 1)..], path, true, 0, default, EntryState.None, 0, 0, 0), "create", null));
        }
        return result;
    }
}
