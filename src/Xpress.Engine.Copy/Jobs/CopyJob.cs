using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>
/// Un trabajo: rutas de uno o varios orígenes hacia unos destinos. Se le pueden seguir tirando
/// rutas mientras copia; cada una se encola y el engine la reparte.
/// </summary>
public sealed class CopyJob
{
    private readonly CopyEngine _engine;
    private readonly TaskCompletionSource<JobResult> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource _planned = NewPlanned(completed: true);
    private int _pendingPlans;

    internal CopyJob(CopyEngine engine, long id, IReadOnlyList<Target> targets, CopyOptions options)
    {
        _engine = engine;
        Id = id;
        Targets = targets;
        Options = options;
        // Su canal de eventos se abre ya: lo que pase antes de que alguien lo lea no se pierde.
        _events = engine.Hub.OpenJob(id);
    }

    private readonly System.Threading.Channels.ChannelReader<CopyEvent> _events;

    /// <summary>Id de la tirada (el <c>JobId</c> de sus eventos).</summary>
    public long Id { get; }
    /// <summary>Los destinos de la tirada.</summary>
    public IReadOnlyList<Target> Targets { get; }
    /// <summary>Las opciones con las que se tiró.</summary>
    public CopyOptions Options { get; }

    /// <summary>Termina cuando todo acabó (copiado, omitido, fallido o cancelado).</summary>
    public Task<JobResult> Completion => _completion.Task;

    /// <summary>
    /// Termina cuando todo lo tirado hasta ahora ya se recorrió y está en cola (por ejemplo, para
    /// ver la lista de ficheros con <see cref="GetTransfers"/>).
    /// </summary>
    public Task WhenPlanned
    {
        get { lock (_engine.Sync) return _planned.Task; }
    }

    /// <summary>Tira más rutas a este trabajo. Vuelve al instante.</summary>
    public void Add(IEnumerable<string> paths) => _engine.Enqueue(this, paths);

    /// <summary>Tira una ruta más a este trabajo. Vuelve al instante.</summary>
    public void Add(string path) => Add([path]);

    /// <summary>Cancela un fichero hacia un destino. Los demás destinos siguen.</summary>
    public void CancelFile(long transferId) => _engine.CancelTransfer(transferId);

    /// <summary>Cancela todo lo que queda de la tirada en todos sus destinos.</summary>
    public void Cancel() => _engine.CancelJob(this);

    /// <summary>
    /// Los eventos de esta tirada, desde que se creó (no hace falta suscribirse antes de copiar), y
    /// termina con su <see cref="JobFinished"/>. Cada evento sale una vez: es para un solo lector. Si
    /// nadie los lee, se guardan los 10 000 últimos; el estado completo siempre está en
    /// <see cref="GetProgress"/>. Lo que no es de una tirada (desconexiones, sesiones) va solo por
    /// <see cref="CopyEngine.Events"/>.
    /// </summary>
    public IAsyncEnumerable<CopyEvent> ReadEventsAsync(CancellationToken cancellationToken = default) =>
        _events.ReadAllAsync(cancellationToken);

    /// <summary>
    /// Cómo va la tirada: ficheros por estado y bytes, con todos sus destinos juntos (un fichero hacia
    /// dos destinos cuenta dos veces). No recorre la lista de ficheros: se puede pedir a menudo.
    /// </summary>
    public JobProgress GetProgress()
    {
        lock (_engine.Sync)
        {
            long written = 0;
            foreach (var t in _running) written += t.BytesWritten;
            return new JobProgress
            {
                JobId = Id,
                Files = _files.Sum(),
                FilesPending = _files[(int)TransferState.Pending],
                FilesRunning = _files[(int)TransferState.Running],
                FilesCompleted = _files[(int)TransferState.Completed],
                FilesSkipped = _files[(int)TransferState.Skipped],
                FilesFailed = _files[(int)TransferState.Failed],
                FilesCancelled = _files[(int)TransferState.Cancelled],
                Bytes = _bytes.Sum(),
                BytesCompleted = _bytes[(int)TransferState.Completed],
                BytesWriting = written,
                BytesSettled = _bytes[(int)TransferState.Completed] + _bytes[(int)TransferState.Skipped]
                    + _bytes[(int)TransferState.Failed] + _bytes[(int)TransferState.Cancelled],
                IsPlanned = _pendingPlans == 0,
                IsFinished = IsFinished,
            };
        }
    }

    /// <summary>Los ficheros de la tirada que siguen abiertos (en cola o copiándose), uno por destino.</summary>
    public IReadOnlyList<TransferInfo> GetTransfers()
    {
        lock (_engine.Sync) return [.. Transfers.Select(t => t.Info)];
    }

    // Estado bajo CopyEngine.Sync.
    internal List<Transfer> Transfers { get; } = [];

    // Progreso, bajo CopyEngine.Sync: ficheros y bytes por estado, y los que se escriben ahora. Los
    // mueve Transfer al cambiar de estado o de tamaño (Track), así pedirlo nunca recorre la lista.
    private readonly int[] _files = new int[6];
    private readonly long[] _bytes = new long[6];
    private readonly HashSet<Transfer> _running = [];

    /// <summary>Añade una transferencia a la tirada y empieza a contarla. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    internal void Attach(Transfer t)
    {
        Transfers.Add(t);
        t.Tracked = true;
        _files[(int)t.State]++;
        _bytes[(int)t.State] += t.File.Length;
        if (t.State == TransferState.Running) _running.Add(t);
    }

    /// <summary>Una transferencia cambia de estado o de tamaño. Bajo <see cref="CopyEngine.Sync"/>.</summary>
    internal void Track(Transfer t, TransferState from, TransferState to, long oldLength, long newLength)
    {
        _files[(int)from]--;
        _bytes[(int)from] -= oldLength;
        _files[(int)to]++;
        _bytes[(int)to] += newLength;
        if (from == TransferState.Running) _running.Remove(t);
        if (to == TransferState.Running) _running.Add(t);
    }
    internal int Open { get; set; }
    internal int PlanFailures { get; set; }
    /// <summary>Orígenes que este trabajo mueve.</summary>
    internal HashSet<string> MoveSources { get; } = new(Planner.PathComparer);
    internal int SourcesRemoved { get; set; }
    /// <summary>Orígenes que se están comprobando y quitando: el trabajo espera a saber cómo acaban.</summary>
    internal int Removing { get; set; }
    internal bool IsFinished => _completion.Task.IsCompleted;

    internal void BeginPlan()
    {
        if (_pendingPlans++ == 0) _planned = NewPlanned(completed: false);
    }

    internal void EndPlan()
    {
        // RunContinuationsAsynchronously: completarla bajo el candado no ejecuta código ajeno aquí.
        if (--_pendingPlans == 0) _planned.TrySetResult();
    }

    internal void TryFinish(EventHub hub)
    {
        if (Open > 0 || _pendingPlans > 0 || Removing > 0 || _completion.Task.IsCompleted) return;
        var result = new JobResult(
            Transfers.Count(t => t.State == TransferState.Completed),
            Transfers.Count(t => t.State == TransferState.Skipped && t.SkipCode != ReasonCode.NoRoom),
            Transfers.Count(t => t.State == TransferState.Failed) + PlanFailures,
            Transfers.Count(t => t.State == TransferState.Cancelled),
            SourcesRemoved,
            MoveSources.Count - SourcesRemoved,
            Transfers.Count(t => t.SkipCode == ReasonCode.NoRoom));
        hub.Publish(new JobFinished(Id, result));
        _completion.TrySetResult(result);
    }

    private static TaskCompletionSource NewPlanned(bool completed)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed) tcs.SetResult();
        return tcs;
    }
}
