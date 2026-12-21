using System.Diagnostics;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Inventory;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.NoRoom;
using Xpress.Engine.Copy.Next.Features.Notify;
using Xpress.Engine.Copy.Next.Features.Pause;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Features.WorkList;

namespace Xpress.Engine.Copy.Next;

/// <summary>
/// La fachada del motor: valida lo que le piden y lo manda al coordinador. No guarda estado de copia ni
/// decide nada; <see cref="Copy"/> nunca bloquea.
/// </summary>
internal sealed class CopyEngine : IAsyncDisposable
{
    /// <summary>Cuánto se espera, al cerrar, a que los trabajadores suelten lo que tienen entre manos.</summary>
    private static readonly TimeSpan CloseLimit = TimeSpan.FromSeconds(10);

    private readonly Composition _parts;
    private readonly TimeProvider _time;
    private readonly bool _recycles;
    private long _lastJob;
    private int _disposed;

    private CopyEngine(EngineOptions options, EngineServices services)
    {
        _time = services.Time ?? TimeProvider.System;
        _recycles = services.RecycleBin is not null;
        _parts = Composition.Build(options, services, Fault);
    }

    public static CopyEngine Create(EngineOptions? options = null, EngineServices? services = null) =>
        new(options ?? new EngineOptions(), services ?? new EngineServices());

    /// <summary>Todos los eventos del motor, desde que se empieza a leer.</summary>
    public IAsyncEnumerable<CopyEvent> Events => _parts.Events.ReadAllAsync();

    /// <summary>
    /// Registra un destino por su raíz. La raíz tiene que existir: el motor nunca la crea (si no está, el
    /// dispositivo no está). La misma raíz es el mismo destino mientras siga conectado, o si vuelve con su
    /// marca de sesión; otro dispositivo en esa ruta es otro destino.
    /// </summary>
    /// <param name="identity">Datos del dispositivo (opcional): sin marca, lo reconocen si vuelve en otra ruta.</param>
    public async Task<TargetId> AddTargetAsync(string root, TargetConfig? config = null, DeviceIdentity? identity = null)
    {
        var full = ExistingRoot(root);
        var marker = SessionMarker.Look(full).Session;
        var markedAt = marker is null ? null : SessionMarker.WrittenAt(full);
        // Sin marca, los que podrían ser él por su identidad: se prueba aquí, en el disco, cuáles tienen
        // allí sus ficheros (el coordinador no hace E/S).
        IReadOnlyList<TargetId> evidenced = [];
        if (marker is null && identity is { IsEmpty: false })
        {
            var candidates = await _parts.Inbox.AskAsync(new FindByIdentity(identity)).ConfigureAwait(false);
            evidenced = [.. candidates.Where(c => c.Sample.Any(s => IsThere(full, s.Relative, s.Length))).Select(c => c.Target)];
        }
        return await _parts.Inbox.AskAsync(new RegisterTarget(full, config ?? new TargetConfig(), marker, markedAt, identity, evidenced)).ConfigureAwait(false);
    }

    /// <summary>
    /// Reengancha a mano un destino desconectado en otra raíz (el cliente sabe que es él). Un destino vacío
    /// que se registró en esa raíz mientras tanto sobra y se retira.
    /// </summary>
    public async Task ReconnectAsync(TargetId target, string root)
    {
        var full = ExistingRoot(root);
        if (await _parts.Inbox.AskAsync(new ReconnectTarget(target, full)).ConfigureAwait(false) is { } refused)
            throw Texts.Error(m => new InvalidOperationException(m), refused, full);
    }

    /// <summary>
    /// Empieza una sesión nueva en un destino sin trabajo abierto: lo entregado se olvida (los ficheros
    /// siguen en el dispositivo) y su marca se reescribe. Devuelve la sesión nueva.
    /// </summary>
    public async Task<Guid> ResetSessionAsync(TargetId target)
    {
        var (session, error) = await _parts.Inbox.AskAsync(new ResetSession(target)).ConfigureAwait(false);
        return session ?? throw Texts.Error(m => new InvalidOperationException(m), error ?? TextKey.UnknownTarget);
    }

    /// <summary>Los destinos registrados, en orden de alta (sin los retirados).</summary>
    public Task<IReadOnlyList<TargetId>> TargetsAsync() => _parts.Inbox.AskAsync(new ListTargets());

    /// <summary>Le pone un alias a un destino (vacío lo quita). Se guarda en mayúsculas.</summary>
    public void SetAlias(TargetId target, string? alias) => _parts.Inbox.Post(new SetAlias(target, alias));

    /// <summary>El alias de un destino (null: sin alias).</summary>
    public Task<string?> AliasAsync(TargetId target) => _parts.Inbox.AskAsync(new GetAlias(target));

    private static string ExistingRoot(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var full = Path.GetFullPath(root);
        if (!Directory.Exists(full))
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.TargetMissing, full);
        return full;
    }

    private static bool IsThere(string root, string relative, long length)
    {
        try { return new FileInfo(Path.Combine(root, relative)) is { Exists: true } file && file.Length == length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Si un destino está conectado. Desconectado, sus ficheros esperan a que vuelva sin gastar intentos.</summary>
    public Task<bool> IsConnectedAsync(TargetId target) => _parts.Inbox.AskAsync(new GetConnected(target));

    /// <summary>La sesión de un destino: la que escribe en su marca.</summary>
    public Task<Guid?> SessionAsync(TargetId target) => _parts.Inbox.AskAsync(new GetSession(target));

    /// <summary>Copia unas rutas (ficheros o carpetas) a unos destinos. Encola y vuelve al momento.</summary>
    public CopyJob Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetId> targets, CopyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(targets);
        if (paths.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.NothingToCopy);
        if (targets.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.NoTargets);
        options ??= new CopyOptions();
        if (options.Move is { Removal: SourceRemoval.Recycle } && !_recycles)
            throw Texts.Error(m => new ArgumentException(m, nameof(options)), TextKey.MoveNeedsRecycleBin);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var id = new JobId(Interlocked.Increment(ref _lastJob));
        var sink = new JobSink();
        var full = paths.Select(p => Path.GetFullPath(Path.TrimEndingDirectorySeparator(p))).ToList();
        _parts.Inbox.Post(new WatchJob(id, sink));
        _parts.Inbox.Post(new StartJob(id, full, [.. targets], options));
        return new CopyJob(id, sink, _parts.Inbox);
    }

    /// <summary>
    /// Pausa un destino. En el acto (por defecto), lo que escribe se corta, su parcial se quita y vuelve a
    /// la cola sin gastar nada; entre ficheros, termina lo que tiene y no empieza nada. Los demás siguen.
    /// </summary>
    public void Pause(TargetId target, PauseAt at = PauseAt.Now) => _parts.Inbox.Post(new PauseTarget(target, at));

    /// <summary>Reanuda un destino. Con la pausa general puesta, espera a que se quite.</summary>
    public void Resume(TargetId target) => _parts.Inbox.Post(new ResumeTarget(target));

    /// <summary>Pausa general: todo para en el acto. Al quitarla, cada destino vuelve a lo que tenía.</summary>
    public void PauseAll() => _parts.Inbox.Post(new PauseAll());

    /// <summary>Quita la pausa general.</summary>
    public void ResumeAll() => _parts.Inbox.Post(new ResumeAll());

    /// <summary>Si un destino se ve en pausa (la suya o la general); sin destino, si hay pausa general.</summary>
    public Task<bool> IsPausedAsync(TargetId? target = null) => _parts.Inbox.AskAsync(new GetPaused(target));

    /// <summary>Cancela todo lo abierto de un destino. Lo que se escribía se corta y su parcial se quita.</summary>
    public void Cancel(TargetId target) => _parts.Inbox.Post(new CancelTarget(target));

    /// <summary>
    /// Cancela un fichero hacia un destino; los demás destinos siguen. Si se escribía, termina como
    /// cancelado después de quitar su parcial. Contesta si estaba vivo.
    /// </summary>
    public Task<bool> CancelFileAsync(TransferId transfer) => _parts.Inbox.AskAsync(new CancelTransfer(transfer));

    /// <summary>Cambia la prioridad de un destino (por defecto 0): con más, su lector lo atiende antes.</summary>
    public void SetPriority(TargetId target, int priority) => _parts.Inbox.Post(new SetPriority(target, priority));

    /// <summary>
    /// La lista de trabajo de un destino: lo que espera, lo que se copia, lo que ya está y lo fallido, en
    /// el orden en que se encoló (o en el que se movió). Lo cancelado sale de la lista.
    /// </summary>
    public Task<IReadOnlyList<WorkItem>> WorkAsync(TargetId target) => _parts.Inbox.AskAsync(new GetWork(target));

    /// <summary>Cuántos ficheros tiene la lista de trabajo de un destino, sin armarla.</summary>
    public Task<int> WorkCountAsync(TargetId target) => _parts.Inbox.AskAsync(new CountWork(target));

    /// <summary>
    /// Copia primero un fichero que espera: es el siguiente de su destino (detrás de lo pedido antes). Si
    /// va por el lector compartido, los demás destinos de ese fichero lo reciben a la vez. Contesta si se
    /// pudo (no si ya se copia o terminó).
    /// </summary>
    public Task<bool> CopyFirstAsync(TargetId target, TransferId transfer) => _parts.Inbox.AskAsync(new CopyFirst(target, transfer));

    /// <summary>
    /// Quita ficheros de la lista de trabajo de un destino: lo que espera o se copia se cancela, lo fallido
    /// se olvida. Lo que ya está en el destino no se quita así (se borra del dispositivo). Contesta cuántos quitó.
    /// </summary>
    public Task<int> RemoveFromWorkAsync(TargetId target, IReadOnlyList<TransferId> transfers)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        return _parts.Inbox.AskAsync(new RemoveFromWork(target, [.. transfers]));
    }

    /// <summary>Lo que no cupo en un destino, en orden: espera a que haya sitio.</summary>
    public Task<IReadOnlyList<NoRoomItem>> NoRoomAsync(TargetId target) => _parts.Inbox.AskAsync(new GetNoRoom(target));

    /// <summary>
    /// Vuelve a planificar lo que no cupo en un destino, en una tirada nueva: lo que siga sin caber vuelve
    /// a la lista. Null si no había nada.
    /// </summary>
    public async Task<CopyJob?> RequeueNoRoomAsync(TargetId target)
    {
        var id = new JobId(Interlocked.Increment(ref _lastJob));
        var sink = new JobSink();
        _parts.Inbox.Post(new WatchJob(id, sink));
        if (await _parts.Inbox.AskAsync(new RequeueNoRoom(target, id)).ConfigureAwait(false)) return new CopyJob(id, sink, _parts.Inbox);
        _parts.Inbox.Post(new UnwatchJob(id));
        return null;
    }

    /// <summary>Vacía la lista de lo que no cupo en un destino. Contesta cuántos había.</summary>
    public Task<int> ClearNoRoomAsync(TargetId target) => _parts.Inbox.AskAsync(new ClearNoRoom(target));

    /// <summary>Lo que hay en un destino según la sesión: ficheros y bytes.</summary>
    public Task<InventoryTotals> InventoryAsync(TargetId target) => _parts.Inbox.AskAsync(new GetInventory(target));

    /// <summary>Las rutas, relativas al destino, que la sesión dejó en él.</summary>
    public Task<IReadOnlyList<string>> DeliveredAsync(TargetId target) => _parts.Inbox.AskAsync(new GetDelivered(target));

    /// <summary>
    /// La memoria vigente. Su techo (<see cref="MemoryProfile.SharedRam"/>) es el objetivo: el efectivo es
    /// el del motor creado.
    /// </summary>
    public Task<MemoryProfile> MemoryAsync() => _parts.Inbox.AskAsync(new GetMemory());

    /// <summary>
    /// Cambia la memoria en marcha, para lo que empiece después. Un preset se vuelve a resolver para este
    /// equipo (no se aceptan valores sueltos a medias). Devuelve si el techo cambia y hace falta crear el
    /// motor de nuevo para tenerlo.
    /// </summary>
    public Task<bool> ApplyMemoryAsync(MemoryProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var resolved = MemoryPresets.For(profile.Preset, MemoryPresets.MachineRam(), _parts.Blocks.Chunk) ?? profile;
        // Los mismos límites que al crear el motor.
        _ = new MemoryOptions
        {
            SharedRam = resolved.SharedRam,
            ProcessRam = resolved.ProcessRam,
            ExtraRam = resolved.ExtraRam,
            KeepFreeRam = resolved.KeepFreeRam,
        };
        return _parts.Inbox.AskAsync(new ApplyMemory(resolved));
    }

    /// <summary>RAM de trozos compartidos en uso: leída y aún sin escribir (sin trabajo, 0).</summary>
    internal long RamInUse => (long)_parts.Blocks.InUse * _parts.Blocks.Chunk;

    /// <summary>Bytes de memoria nativa pedidos al sistema (0 con búferes gestionados o sin trabajo).</summary>
    internal long NativeLiveBytes => _parts.Blocks.Native ? _parts.Blocks.LiveBytes : 0;

    /// <summary>Búferes de trozos compartidos en uso y guardados (diagnóstico: sin trabajo, los dos a 0).</summary>
    internal (int InUse, int Idle) Blocks => (_parts.Blocks.InUse, _parts.Blocks.Idle);

    /// <summary>
    /// Cierra el motor: corta lo que está en marcha (los parciales se quitan), y toda tirada termina con
    /// lo que no acabó como cancelado.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await _parts.Closing.CancelAsync().ConfigureAwait(false);
        await _parts.Work.DrainAsync(CloseLimit, _time).ConfigureAwait(false);
        await _parts.Inbox.AskAsync(new CloseTransfers()).ConfigureAwait(false);
        await _parts.Inbox.AskAsync(new CloseJobs()).ConfigureAwait(false);
        await _parts.Coordinator.DisposeAsync().ConfigureAwait(false);
        _parts.Events.Complete();
        _parts.Blocks.Clear();
        _parts.Closing.Dispose();
    }

    /// <summary>Un fallo del propio motor (un error de programación, no de un fichero): se deja constancia.</summary>
    private static void Fault(Exception error, object source) =>
        Trace.TraceError("Xpress.Engine.Copy.Next fault in {0}: {1}", source, error);
}
