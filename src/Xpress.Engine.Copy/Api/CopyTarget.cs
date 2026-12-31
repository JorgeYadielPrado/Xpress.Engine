using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Retry;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.WorkList;

namespace Xpress.Engine.Copy;

/// <summary>
/// Un destino, visto por quien usa el motor: todo lo que se le puede pedir o preguntar. Es solo su id y a
/// quién preguntar: no guarda ningún dato del destino, que podría quedarse viejo. Dos que son el mismo
/// destino son iguales.
/// </summary>
internal sealed class CopyTarget : IEquatable<CopyTarget>
{
    private readonly IInbox _inbox;
    private readonly JobStarter _jobs;
    private readonly DiskCheck _disk;
    private readonly IDevices _devices;

    internal CopyTarget(TargetId id, IInbox inbox, JobStarter jobs, DiskCheck disk, IDevices devices)
    {
        Id = id;
        _inbox = inbox;
        _jobs = jobs;
        _disk = disk;
        _devices = devices;
    }

    /// <summary>Su id: el que llevan los eventos.</summary>
    public TargetId Id { get; }

    // ───────── conexión y sesión ─────────

    /// <summary>Si está conectado. Desconectado, sus ficheros esperan a que vuelva sin gastar intentos.</summary>
    public Task<bool> IsConnectedAsync() => _inbox.AskAsync(new GetConnected(Id));

    /// <summary>
    /// Lo reengancha a mano, desconectado, en otra raíz (el cliente sabe que es él). Conectado, solo si las dos raíces son
    /// el mismo disco (acaban de darle letra): sigue por la nueva. Un destino vacío que se registró en ella mientras tanto sobra
    /// y se retira.
    /// </summary>
    public async Task ReconnectAsync(string root)
    {
        var full = _devices.Existing(root);
        var seen = await Task.Run(() => _devices.At(full).Marker.Look(full)).ConfigureAwait(false);
        if (await _inbox.AskAsync(new ReconnectTarget(Id, full, await IsSameDiskAsync(full).ConfigureAwait(false), seen.Uuid)).ConfigureAwait(false) is { } refused)
        {
            throw Texts.Error(m => new InvalidOperationException(m), refused, full);
        }
    }

    /// <summary>
    /// Lo que hay aquí es ese aparato: desde ahora lo lleva escrito. Si aquel esperaba en otro destino, vuelve a él, y este se retira.
    /// </summary>
    public async Task IdentifyAsync(Guid uuid)
    {
        if (await _inbox.AskAsync(new IdentifyTarget(Id, uuid)).ConfigureAwait(false) is { } refused)
        {
            throw Texts.Error(m => new InvalidOperationException(m), refused);
        }
    }

    /// <summary>Se comprobó que es él, y estos son sus números de serie: el de su volumen cambia al formatearlo.</summary>
    public void SetIdentity(DeviceIdentity identity) => _inbox.Post(new SetIdentity(Id, identity));

    private async Task<bool> IsSameDiskAsync(string root) =>
        await SessionAsync().ConfigureAwait(false) is { } session
        && await _inbox.AskAsync(new WhereIs(session)).ConfigureAwait(false) is { } now
        && !Paths.Comparer.Equals(now, root)
        && await Task.Run(() => _devices.At(root).Marker.IsSame(root, now)).ConfigureAwait(false);

    /// <summary>Su sesión: la que escribe en su marca. Null si se retiró.</summary>
    public Task<Guid?> SessionAsync() => _inbox.AskAsync(new GetSession(Id));

    /// <summary>
    /// Empieza una sesión nueva, sin trabajo abierto: lo entregado se olvida (los ficheros siguen en el
    /// dispositivo) y su marca se reescribe. Devuelve la sesión nueva.
    /// </summary>
    public async Task<Guid> ResetSessionAsync()
    {
        var (session, error) = await _inbox.AskAsync(new ResetSession(Id)).ConfigureAwait(false);
        return session ?? throw Texts.Error(m => new InvalidOperationException(m), error ?? TextKey.UnknownTarget);
    }

    /// <summary>Le pone un alias (vacío lo quita). Se guarda en mayúsculas.</summary>
    public void SetAlias(string? alias) => _inbox.Post(new SetAlias(Id, alias));

    /// <summary>Su alias (null: sin alias).</summary>
    public Task<string?> AliasAsync() => _inbox.AskAsync(new GetAlias(Id));

    /// <summary>Lo que quieras anotar de él en el historial (nombre, tipo…). El motor no lo mira.</summary>
    public void SetLabels(IReadOnlyDictionary<string, string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        _inbox.Post(new SetLabels(Id, new Dictionary<string, string>(labels)));
    }

    // ───────── parar y seguir ─────────

    /// <summary>
    /// Lo pausa. En el acto (por defecto), lo que escribe se corta, su parcial se quita y vuelve a la cola
    /// sin gastar nada; entre ficheros, termina lo que tiene y no empieza nada. Los demás siguen.
    /// </summary>
    public void Pause(PauseAt at = PauseAt.Now) => _inbox.Post(new PauseTarget(Id, at));

    /// <summary>Lo reanuda. Con la pausa general puesta, espera a que se quite.</summary>
    public void Resume() => _inbox.Post(new ResumeTarget(Id));

    /// <summary>Si se ve en pausa (la suya o la general).</summary>
    public Task<bool> IsPausedAsync() => _inbox.AskAsync(new GetPaused(Id));

    /// <summary>Cancela todo lo que le falta, también lo que no cabía y lo que aún se está leyendo. Lo que se escribía se corta y su parcial se quita.</summary>
    public void Cancel() => _inbox.Post(new CancelTarget(Id));

    /// <summary>Su configuración de ahora. Null si se retiró.</summary>
    public Task<TargetConfig?> ConfigAsync() => _inbox.AskAsync(new GetConfig(Id));

    /// <summary>Cambia su prioridad (por defecto 0): con más, su lector lo atiende antes.</summary>
    public void SetPriority(int priority) => _inbox.Post(new SetPriority(Id, priority));

    /// <summary>
    /// Cambia cómo se escribe en él lo próximo que se empiece: por ejemplo, con caché si contesta
    /// <see cref="ReasonCode.UnbufferedNotSupported"/>. Sin caché exige un trozo alineado; si no lo está, lanza.
    /// </summary>
    public async Task SetWriteModeAsync(WriteMode mode)
    {
        if (await _inbox.AskAsync(new SetWriteMode(Id, mode)).ConfigureAwait(false) is { } error)
        {
            throw Texts.Error(m => new ArgumentException(m), error);
        }
    }

    // ───────── su lista de trabajo ─────────

    /// <summary>
    /// Su lista de trabajo: lo que espera, lo que se copia, lo que ya está y lo fallido, en el orden en que
    /// se encoló (o en el que se movió). Lo cancelado sale de la lista.
    /// </summary>
    public Task<IReadOnlyList<WorkItem>> WorkAsync() => _inbox.AskAsync(new GetWork(Id));

    /// <summary>Lo que su lista tiene en una de sus carpetas («» es la raíz): para enseñarla sin traer la lista entera.</summary>
    public Task<FolderWork> WorkInAsync(string folder) => _inbox.AskAsync(new GetFolderWork(Id, folder));

    /// <summary>Cuántos ficheros tiene su lista de trabajo, sin armarla.</summary>
    public Task<int> WorkCountAsync() => _inbox.AskAsync(new CountWork(Id));

    /// <summary>
    /// Copia primero un fichero que espera: es su siguiente (detrás de lo pedido antes). Si va por el lector
    /// compartido, los demás destinos de ese fichero lo reciben a la vez. Contesta si se pudo (no si ya se
    /// copia o terminó).
    /// </summary>
    public Task<bool> CopyFirstAsync(TransferId transfer) => _inbox.AskAsync(new CopyFirst(Id, transfer));

    /// <summary>
    /// Pone unos ficheros que esperan en otro sitio de su lista, juntos y en el orden dado, que se guarda con la sesión. Solo en un
    /// destino aislado: en uno compartido elige el lector, que va para todos. Contesta si se movió algo.
    /// </summary>
    /// <param name="before">Delante de cuál, que aún espere; null, al final.</param>
    public Task<bool> MoveInWorkAsync(IReadOnlyList<TransferId> transfers, TransferId? before = null)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        return _inbox.AskAsync(new MoveInWork(Id, [.. transfers], before));
    }

    /// <summary>
    /// Quita ficheros de su lista: lo que espera o se copia se cancela, lo fallido se olvida. Lo que ya está
    /// en el destino no se quita así (se borra del dispositivo). Contesta cuántos quitó.
    /// </summary>
    public Task<int> RemoveFromWorkAsync(IReadOnlyList<TransferId> transfers)
    {
        ArgumentNullException.ThrowIfNull(transfers);
        return _inbox.AskAsync(new RemoveFromWork(Id, [.. transfers]));
    }

    /// <summary>
    /// Vuelve a copiar lo que falló, también lo definitivo (se habrá arreglado), en una tirada nueva. Null si
    /// no había nada. Lo que falló porque se desconectó vuelve solo cuando vuelve él.
    /// </summary>
    public async Task<CopyJob?> RetryFailedAsync()
    {
        var job = _jobs.Open();
        if (await _inbox.AskAsync(new RetryFailed(Id, job.Id)).ConfigureAwait(false))
        {
            return job;
        }

        _jobs.Discard(job);
        return null;
    }

    /// <summary>Lo que no cupo: verlo, volver a encolarlo o vaciarlo.</summary>
    public NoRoomList NoRoom => new(Id, _inbox, _jobs);

    /// <summary>Cambia qué se hace desde ahora con lo que no quepa. Lo que ya espera en «No caben» se queda.</summary>
    /// <param name="keep">Espera en «No caben»; si no, se descarta (<see cref="TargetConfig.KeepNoRoom"/>).</param>
    /// <param name="autoRequeue">Entra solo cuando hay sitio (<see cref="TargetConfig.AutoRequeueNoRoom"/>).</param>
    public void SetNoRoom(bool keep, bool autoRequeue) => _inbox.Post(new SetNoRoom(Id, keep, autoRequeue));

    // ───────── lo que hay en él ─────────

    /// <summary>Lo que hay en él según la sesión: ficheros y bytes.</summary>
    public Task<InventoryTotals> InventoryAsync() => _inbox.AskAsync(new GetInventory(Id));

    /// <summary>Las rutas, relativas a su raíz, que la sesión dejó en él.</summary>
    public Task<IReadOnlyList<string>> DeliveredAsync() => _inbox.AskAsync(new GetDelivered(Id));

    /// <summary>
    /// Mira en el disco si sigue ahí todo lo que la sesión dejó, y contesta lo que hay: lo que otro programa borró
    /// deja de contar. El motor no lo mira solo; se pide cuando algo cambió por fuera.
    /// </summary>
    /// <param name="paths">Solo esas rutas (relativas) y lo de dentro. Null, todo.</param>
    /// <param name="renames">De esas, las que cambiaron de nombre, en orden: siguen contando en la nueva.</param>
    public Task<InventoryTotals> RefreshAsync(IReadOnlyList<string>? paths = null, IReadOnlyList<(string From, string To)>? renames = null) => _disk.RunAsync(Id, paths, renames ?? [], ChangedBy.Others);

    /// <summary>Anota en el historial lo que otro programa quitó o puso en él (rutas relativas). Lo entregado lo anota <see cref="RefreshAsync"/>.</summary>
    public void NoteOutside(IReadOnlyList<SyncFile> gone, IReadOnlyList<SyncFile> arrived) => _inbox.Post(new NoteOutside(Id, [.. gone], [.. arrived]));

    /// <summary>
    /// Quita de lo entregado esas rutas (o lo de dentro, si son carpetas) sin mirar ni tocar el disco: para lo que se sabe que ya no
    /// está con el destino desconectado. Cuenta como borrado por fuera. Lo que se copia ahí no se toca. Contesta cuántas quitó.
    /// </summary>
    public Task<int> ForgetDeliveredAsync(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return _inbox.AskAsync(new ForgetDelivered(Id, [.. paths.Select(ChangeRules.Normalize).OfType<string>()]));
    }

    /// <summary>
    /// Pide tocar unas rutas suyas (relativas) mientras el motor copia. Falla si algo de ahí se copia o espera turno;
    /// con <paramref name="waitForOpen"/>, espera a que termine (tras cancelarlo, por ejemplo).
    /// </summary>
    public Task<TargetChange> ChangeAsync(IReadOnlyList<string> paths, bool waitForOpen = false, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0)
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.PathOutsideTarget, "");
        }

        List<string> items = [.. paths.Select(p => ChangeRules.Normalize(p) ?? throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.PathOutsideTarget, p))];
        return TargetChange.StartAsync(new ChangeTicket(Id, items, waitForOpen), _inbox, _disk, cancel);
    }

    // ───────── identidad ─────────

    /// <summary>Si es un destino del motor de <paramref name="inbox"/>: los ids de dos motores se repiten.</summary>
    internal bool BelongsTo(IInbox inbox) => ReferenceEquals(_inbox, inbox);

    public bool Equals(CopyTarget? other) => other is not null && other.Id == Id && other.BelongsTo(_inbox);

    public override bool Equals(object? obj) => Equals(obj as CopyTarget);

    public override int GetHashCode() => Id.GetHashCode();

    public override string ToString() => $"CopyTarget {Id.Value}";
}
