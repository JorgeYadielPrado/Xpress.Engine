using System.Collections.Concurrent;
using System.Threading.Channels;

namespace Xpress.Engine.Host.Services;

/// <summary>Resultado de un borrado pedido desde el explorador: lo que devolver, o el error.</summary>
internal sealed record DeleteOutcome(object? Result, HostError? Error);

/// <summary>Cómo van los borrados de un destino: el que se hace ahora y cuántos esperan detrás.</summary>
internal sealed record DeleteStatus(DeleteProgress? Current, int Queued);

/// <summary>
/// Una acción del explorador que aún no se hizo (el celular está terminando un fichero): crear
/// (<c>create</c>, en <paramref name="Path"/> la carpeta nueva), renombrar (<c>rename</c>, a
/// <paramref name="Name"/>) o borrar (<c>delete</c>). La interfaz la enseña atenuada.
/// Una carpeta por crear que aún no empezó se puede renombrar (<see cref="DeleteService.RenamePending"/>):
/// se crea ya con el nombre final, en un solo viaje.
/// </summary>
internal sealed class PendingEdit(string Kind, string Path, string? Name = null)
{
    public string Kind { get; } = Kind;
    public string Path { get; internal set; } = Path;
    public string? Name { get; internal set; } = Name;
    /// <summary>Ya está en manos del dispositivo: no cambia más. Solo con el candado de su cola.</summary>
    internal bool Started { get; set; }
}

/// <summary>
/// Borrados en los destinos, en cola como en el Copier: un canal por destino con un solo consumidor.
/// Se pueden pedir borrados seguidos aunque otro esté en marcha: esperan su turno y se hacen en orden,
/// de uno en uno en cada destino. En un dispositivo lento tardan: su progreso sale en la foto del
/// destino («deleting») y el resultado llega al feed.
/// <para>
/// En un destino que no es una carpeta de este equipo (un celular), crear carpeta y renombrar van
/// por la misma cola (<see cref="EditAsync"/>): el teléfono solo hace una cosa a la vez y puede estar
/// terminando un fichero. Lo pendiente se ve en el explorador (<see cref="PendingOf"/>).
/// </para>
/// </summary>
internal sealed class DeleteService(EventFeed feed, DeviceCatalog devices) : IAsyncDisposable
{
    // Lo que se espera a un borrado antes de dejarlo en segundo plano.
    private static readonly TimeSpan Wait = TimeSpan.FromMilliseconds(400);

    /// <summary>Un borrado en cola: lo que hace y cómo avisa de que terminó.</summary>
    /// <paramref name="Deletes"/>: borra (crear y renombrar van por la misma cola, pero no son borrados).
    private sealed record Work(Func<DeleteJob, Task> Run, CancellationToken Token, bool Deletes);

    /// <summary>La cola de un destino: su canal, su consumidor y lo que está haciendo.</summary>
    private sealed class TargetQueue
    {
        public Channel<Work> Channel { get; } = System.Threading.Channels.Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleReader = true });
        public Task Consumer { get; set; } = Task.CompletedTask;
        public int Queued;
        public DeleteJob? Current;
        // Lo mismo contando solo los borrados: es lo que se enseña como «borrando».
        public int QueuedDeletes;
        public DeleteJob? CurrentDelete;
        public List<PendingEdit> Pending { get; } = [];   // con su propio candado
        // Lo encolado hasta ahora se cancela junto: cancelar cambia el de los que vengan después.
        public CancellationTokenSource Cancel = new();
    }

    /// <summary>¿Es un error del explorador que se le cuenta al usuario (y no un fallo del servidor)?</summary>
    public static bool IsRefusal(Exception e) =>
        e is ArgumentException or InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException;

    private readonly ConcurrentDictionary<int, TargetQueue> _queues = new();
    private readonly Lock _sync = new();
    private readonly List<Task> _background = [];

    /// <summary>Cómo van los borrados de ese destino, o null si no borra ni tiene nada en cola.</summary>
    public DeleteStatus? StatusOf(int targetId)
    {
        if (!_queues.TryGetValue(targetId, out var queue)) return null;
        var current = Volatile.Read(ref queue.CurrentDelete);
        var queued = Volatile.Read(ref queue.QueuedDeletes);
        return current is null && queued == 0 ? null : new DeleteStatus(current?.Last, queued);
    }

    /// <summary>
    /// Borra esas rutas del destino. Si es lo único en cola y acaba enseguida, devuelve el resultado;
    /// si no, sigue en segundo plano (o espera su turno) y devuelve <c>running = true</c>.
    /// <paramref name="keep"/>: la carpeta abierta en el explorador, que se queda aunque se vacíe.
    /// </summary>
    public async Task<DeleteOutcome> DeleteAsync(Target t, string[] paths, string? keep = null)
    {
        if (devices.DeviceOf(t.Root) is { CanDelete: false } device)
            return new(null, HostTexts.Error("DeviceDeleteNotAllowed", device.Name));
        var done = new TaskCompletionSource<DeleteResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var edits = paths.Select(p => new PendingEdit("delete", p)).ToList();
        var queued = Enqueue(t, async job =>
        {
            try { done.SetResult(await Task.Run(() => t.Explorer.Delete(paths, job, keep, job.Token)).ConfigureAwait(false)); }
            catch (Exception e)
            {
                done.SetException(e);
            }
            finally { Unmark(t, edits); }
        }, edits);
        if (await Task.WhenAny(done.Task, Task.Delay(Wait)).ConfigureAwait(false) != done.Task)
        {
            // Sigue borrando, o espera a los de antes: el resultado irá al feed.
            Track(FinishAsync(t, done.Task));
            return new(new { Files = 0, Bytes = 0L, Running = true, Queued = queued, Failed = Array.Empty<object>() }, null);
        }
        try { return new(Done(t, await done.Task.ConfigureAwait(false)), null); }
        catch (OperationCanceledException)
        {
            return new(new { Files = 0, Bytes = 0L, Cancelled = true, Running = false, Queued = 0, Failed = Array.Empty<object>() }, null);
        }
        catch (Exception e)
        {
            return new(null, HostError.From(e));
        }
    }

    /// <summary>
    /// Cancela los borrados de ese destino: el que se hace ahora (se para tras el fichero en curso; lo
    /// borrado se queda borrado) y los que esperan su turno. Lo que se pida después va normal.
    /// Devuelve si había algo que cancelar.
    /// </summary>
    public bool Cancel(int targetId)
    {
        if (!_queues.TryGetValue(targetId, out var queue)) return false;
        CancellationTokenSource old;
        lock (_sync)
        {
            old = queue.Cancel;
            queue.Cancel = new CancellationTokenSource();
        }
        var busy = Volatile.Read(ref queue.Current) is not null || Volatile.Read(ref queue.Queued) > 0;
        old.Cancel();   // fuera del candado
        return busy;
    }

    /// <summary>
    /// Crear carpeta o renombrar por la cola del destino. Si acaba enseguida, devuelve su resultado;
    /// si no (el celular está terminando un fichero), sigue detrás, se ve como pendiente y devuelve
    /// <c>pending = true</c>; cómo acabó llega al feed.
    /// </summary>
    public async Task<DeleteOutcome> EditAsync(Target t, PendingEdit edit, Func<object> action, Func<object, string>? note = null)
    {
        var done = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        List<PendingEdit> edits = [edit];
        Enqueue(t, async _ =>
        {
            // Desde aquí ya no se le cambia el nombre: lo que se haga, se hace con el que tenga ahora.
            if (_queues.TryGetValue(t.Id, out var queue)) lock (queue.Pending) edit.Started = true;
            try { done.SetResult(await Task.Run(action).ConfigureAwait(false)); }
            catch (Exception e)
            {
                done.SetException(e);
            }
            finally { Unmark(t, edits); }
        }, edits, deletes: false);
        if (await Task.WhenAny(done.Task, Task.Delay(Wait)).ConfigureAwait(false) != done.Task)
        {
            Track(FinishEditAsync(t, done.Task, note));
            // La ruta que tendrá (la de la carpeta por crear): la interfaz la enseña y deja escribir su nombre.
            return new(new { Pending = true, Path = edit.Kind == "create" ? edit.Path : null }, null);
        }
        try
        {
            var result = await done.Task.ConfigureAwait(false);
            if (note?.Invoke(result) is { } text) feed.Note(HostTexts.Format("NoteDeviceText", devices.NameOf(t.Root), text), "acc");
            return new(result, null);
        }
        catch (Exception e)
        {
            return new(null, HostError.From(e));
        }
    }

    /// <summary>
    /// Renombrar una carpeta que aún espera para crearse: se cambia lo pendiente y se crea ya con ese
    /// nombre (un solo viaje al dispositivo). Devuelve su ruta nueva, o null si no hay tal cosa pendiente
    /// o ya empezó (entonces se renombra como siempre, detrás).
    /// </summary>
    public string? RenamePending(Target t, string path, string name)
    {
        if (!_queues.TryGetValue(t.Id, out var queue)) return null;
        static string Norm(string p) => p.Replace('\\', '/').Trim('/');
        var wanted = Norm(path);
        lock (queue.Pending)
        {
            var edit = queue.Pending.FirstOrDefault(e => e is { Kind: "create", Started: false }
                && string.Equals(Norm(e.Path), wanted, StringComparison.OrdinalIgnoreCase));
            if (edit is null) return null;
            var cut = wanted.LastIndexOf('/');
            edit.Name = name.Trim();
            edit.Path = (cut < 0 ? "" : wanted[..(cut + 1)]) + edit.Name;
            return edit.Path;
        }
    }

    /// <summary>Lo que espera su turno en ese destino (crear, renombrar, borrar), en orden.</summary>
    public IReadOnlyList<PendingEdit> PendingOf(int targetId)
    {
        if (!_queues.TryGetValue(targetId, out var queue)) return [];
        lock (queue.Pending) return [.. queue.Pending];
    }

    private void Unmark(Target t, List<PendingEdit> edits)
    {
        if (!_queues.TryGetValue(t.Id, out var queue)) return;
        lock (queue.Pending) foreach (var e in edits) queue.Pending.Remove(e);
    }

    private async Task FinishEditAsync(Target t, Task<object> task, Func<object, string>? note)
    {
        try
        {
            var result = await task.ConfigureAwait(false);
            if (note?.Invoke(result) is { } text) feed.Note(HostTexts.Format("NoteDeviceText", devices.NameOf(t.Root), text), "acc");
        }
        catch (Exception e)
        {
            feed.Note(HostTexts.Format("NoteActionFailed", devices.NameOf(t.Root), e.Message), "warn");
        }
    }

    /// <summary>
    /// Quitar tirando: encola en cada destino lo que dicen los planes. Devuelve en cuántos destinos se
    /// encoló; el resultado de cada uno va al feed.
    /// </summary>
    public int StartRemoval(IReadOnlyList<RemovalPlan> plans, IReadOnlyList<Target> targets)
    {
        var started = 0;
        foreach (var plan in plans)
        {
            var t = targets.First(x => x.Id == plan.TargetId);
            var name = devices.NameOf(t.Root);
            if (plan.Refused is not null || devices.DeviceOf(t.Root) is { CanDelete: false } || plan.Remove.Count == 0 && plan.InWork.Count == 0)
            {
                if (plan.Different.Count > 0) feed.Note(HostTexts.Format("NoteRemoveDifferentKept", name, plan.Different.Count), "warn");
                continue;
            }
            started++;
            Enqueue(t, job => RemoveAsync(t, name, plan, job));
        }
        return started;
    }

    /// <summary>
    /// Pone un borrado en la cola del destino (creándola, con su consumidor, si no existe). Nunca
    /// bloquea. Devuelve cuántos tiene delante.
    /// </summary>
    private int Enqueue(Target t, Func<DeleteJob, Task> run, List<PendingEdit>? edits = null, bool deletes = true)
    {
        var queue = _queues.GetOrAdd(t.Id, _ => new TargetQueue());
        if (edits is not null) lock (queue.Pending) queue.Pending.AddRange(edits);
        lock (_sync)
        {
            if (queue.Consumer.IsCompleted) queue.Consumer = ConsumeAsync(queue, t);
        }
        var ahead = Interlocked.Increment(ref queue.Queued) - 1 + (Volatile.Read(ref queue.Current) is null ? 0 : 1);
        if (deletes) Interlocked.Increment(ref queue.QueuedDeletes);
        CancellationToken token;
        lock (_sync) token = queue.Cancel.Token;
        if (!queue.Channel.Writer.TryWrite(new Work(run, token, deletes)))
        {
            Interlocked.Decrement(ref queue.Queued);   // solo al cerrar: no se acepta nada más
            if (deletes) Interlocked.Decrement(ref queue.QueuedDeletes);
            if (edits is not null) lock (queue.Pending) foreach (var e in edits) queue.Pending.Remove(e);
        }
        return ahead;
    }

    /// <summary>El consumidor de un destino: un borrado tras otro, en el orden en que se pidieron.</summary>
    private async Task ConsumeAsync(TargetQueue queue, Target t)
    {
        await Task.Yield();
        await foreach (var work in queue.Channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var job = new DeleteJob(work.Token);
            if (work.Deletes) Volatile.Write(ref queue.CurrentDelete, job);
            Volatile.Write(ref queue.Current, job);
            // Primero el que está en curso y luego se descuenta de la cola: nunca se ve vacía a mitad.
            if (work.Deletes) Interlocked.Decrement(ref queue.QueuedDeletes);
            Interlocked.Decrement(ref queue.Queued);
            // Cada trabajo responde de sus propios errores; si aun así se escapa uno, la cola no muere
            // con él: lo que viene detrás se sigue haciendo.
            try { await work.Run(job).ConfigureAwait(false); }
            catch (Exception e) { feed.Note(HostTexts.Format("NoteActionFailed", devices.NameOf(t.Root), e.Message), "warn"); }
            finally
            {
                if (work.Deletes) Volatile.Write(ref queue.CurrentDelete, null);
                Volatile.Write(ref queue.Current, null);
            }
        }
    }

    private async Task RemoveAsync(Target t, string name, RemovalPlan plan, DeleteJob job)
    {
        try
        {
            var result = await t.Explorer.RemoveDroppedAsync(plan, job, job.Token).ConfigureAwait(false);
            feed.Note(HostTexts.Format("NoteRemoveDone", name, result.Cancelled ? HostTexts.Get("NoteRemoveCancelledPrefix") : "",
                    HostTexts.Plural("CountFiles", result.Files), Format.Size(result.Bytes))
                + (plan.InWork.Count > 0 ? HostTexts.Format("NoteRemoveOutsideWork", plan.InWork.Count) : "")
                + (plan.Different.Count > 0 ? HostTexts.Format("NoteRemoveDifferentLeft", plan.Different.Count) : "")
                + (result.Failed.Count > 0 ? HostTexts.Format("NoteRemoveNotRemoved", result.Failed.Count, result.Failed[0].Reason) : ""),
                result.Failed.Count > 0 || plan.Different.Count > 0 ? "warn" : "acc");
        }
        catch (OperationCanceledException)
        {
            feed.Note(HostTexts.Format("NoteRemoveCancelled", name), "warn");
        }
        catch (Exception e)
        {
            feed.Note(HostTexts.Format("NoteRemoveFailed", name, e.Message), "warn");
        }
    }

    private object Done(Target t, DeleteResult result)
    {
        feed.Note(HostTexts.Format("NoteDeleteDone", devices.NameOf(t.Root), result.Cancelled ? HostTexts.Get("NoteDeleteCancelledPrefix") : "",
                HostTexts.Plural("CountFiles", result.Files), Format.Size(result.Bytes))
            + (result.Failed.Count > 0 ? HostTexts.Format("NoteDeleteNotDeleted", result.Failed.Count, result.Failed[0].Reason) : ""),
            result.Failed.Count > 0 ? "warn" : "acc");
        return new { result.Files, result.Bytes, result.Cancelled, Running = false, Queued = 0, Failed = result.Failed.Select(f => new { f.Path, f.Reason }) };
    }

    private async Task FinishAsync(Target t, Task<DeleteResult> task)
    {
        try { Done(t, await task.ConfigureAwait(false)); }
        catch (OperationCanceledException)
        {
            feed.Note(HostTexts.Format("NoteDeleteCancelled", devices.NameOf(t.Root)), "warn");
        }
        catch (Exception e)
        {
            feed.Note(HostTexts.Format("NoteDeleteFailed", devices.NameOf(t.Root), e.Message), "warn");
        }
    }

    // Los avisos en segundo plano se guardan para que ninguna tarea quede sin esperar.
    private void Track(Task task)
    {
        lock (_sync)
        {
            _background.RemoveAll(x => x.IsCompleted);
            _background.Add(task);
        }
    }

    /// <summary>Al cerrar: no se aceptan más borrados y se terminan los que están en cola.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var queue in _queues.Values) queue.Channel.Writer.TryComplete();
        Task[] pending;
        lock (_sync) pending = [.. _queues.Values.Select(q => q.Consumer), .. _background];
        await Task.WhenAll(pending).ConfigureAwait(false);
    }
}
