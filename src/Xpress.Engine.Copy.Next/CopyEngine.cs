using System.Diagnostics;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Inventory;
using Xpress.Engine.Copy.Next.Features.Jobs;
using Xpress.Engine.Copy.Next.Features.Notify;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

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
    private long _lastJob;
    private int _disposed;

    private CopyEngine(EngineOptions options, EngineServices services)
    {
        _time = services.Time ?? TimeProvider.System;
        _parts = Composition.Build(options, services, Fault);
    }

    public static CopyEngine Create(EngineOptions? options = null, EngineServices? services = null) =>
        new(options ?? new EngineOptions(), services ?? new EngineServices());

    /// <summary>Todos los eventos del motor, desde que se empieza a leer.</summary>
    public IAsyncEnumerable<CopyEvent> Events => _parts.Events.ReadAllAsync();

    /// <summary>
    /// Registra un destino por su raíz. La raíz tiene que existir: el motor nunca la crea (si no está, el
    /// dispositivo no está). La misma raíz dos veces es el mismo destino.
    /// </summary>
    public Task<TargetId> AddTargetAsync(string root, TargetConfig? config = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var full = Path.GetFullPath(root);
        if (!Directory.Exists(full))
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.TargetMissing, full);
        return _parts.Inbox.AskAsync(new RegisterTarget(full, config ?? new TargetConfig()));
    }

    /// <summary>Copia unas rutas (ficheros o carpetas) a unos destinos. Encola y vuelve al momento.</summary>
    public CopyJob Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetId> targets, CopyOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(targets);
        if (paths.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(paths)), TextKey.NothingToCopy);
        if (targets.Count == 0) throw Texts.Error(m => new ArgumentException(m, nameof(targets)), TextKey.NoTargets);
        options ??= new CopyOptions();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var id = new JobId(Interlocked.Increment(ref _lastJob));
        var sink = new JobSink();
        var full = paths.Select(p => Path.GetFullPath(Path.TrimEndingDirectorySeparator(p))).ToList();
        _parts.Inbox.Post(new WatchJob(id, sink));
        _parts.Inbox.Post(new StartJob(id, full, [.. targets], options));
        return new CopyJob(id, sink);
    }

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
