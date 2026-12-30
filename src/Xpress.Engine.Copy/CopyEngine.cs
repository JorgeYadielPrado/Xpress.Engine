using System.Globalization;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy;

/// <summary>
/// La fachada del motor: valida lo que le piden y lo manda al coordinador. No guarda estado de copia ni
/// decide nada; <see cref="Copy"/> nunca bloquea. Lo que es de un destino se le pide a él
/// (<see cref="CopyTarget"/>), y lo de una tirada, a ella (<see cref="CopyJob"/>).
/// </summary>
internal sealed class CopyEngine : IAsyncDisposable
{
    private readonly Composition _parts;
    private readonly TimeProvider _time;
    private readonly bool _recycles;
    private readonly JobStarter _jobs;
    private readonly DeviceRecognizer _recognizer;
    private readonly CopyStarter _starter;
    private int _disposed;

    private CopyEngine(EngineOptions options, EngineServices services)
    {
        _time = services.Time ?? TimeProvider.System;
        _recycles = services.RecycleBin is not null;
        _parts = Composition.Build(options, services);
        _jobs = new JobStarter(_parts.Inbox, _parts.Ids);
        _recognizer = new DeviceRecognizer(_parts.Probes, _parts.Devices, _parts.Blocks.Chunk);
        _starter = new CopyStarter(_parts.Inbox, _jobs, _recycles);
    }

    public static CopyEngine Create(EngineOptions? options = null, EngineServices? services = null) =>
        new(options ?? new EngineOptions(), services ?? new EngineServices());

    /// <summary>Todos los eventos del motor, desde que se empieza a leer.</summary>
    public IAsyncEnumerable<CopyEvent> Events => _parts.Events.ReadAllAsync();

    /// <summary>Lo mismo, desde ya y para quien quiera saber si le queda algo por leer. Se suelta cerrándolo.</summary>
    public EventFeed OpenEvents() => new(_parts.Events.Subscribe());

    /// <summary>
    /// El idioma de los textos. Se puede cambiar mientras copia: lo que se diga después sale en el nuevo. Null, inglés.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public CultureInfo Culture
    {
        get => _parts.Language.Current;
        set => _parts.Language.Current = value!;
    }

    /// <summary>
    /// La frase de cada evento, en el idioma del motor, con el alias o la raíz de cada destino. Sin esto no hay que
    /// traducir nada en la interfaz.
    /// </summary>
    public async Task<string> DescribeAsync(CopyEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var names = await _parts.Inbox.AskAsync(new GetNames()).ConfigureAwait(false);
        return EventTexts.Describe(e, Culture, id => names.GetValueOrDefault(id, $"#{id.Value}"));
    }

    /// <summary>El mensaje de un error del motor en su idioma; si no es suyo, el que traiga.</summary>
    public string Describe(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Texts.Describe(error, Culture);
    }

    /// <summary>
    /// Registra un destino por su raíz. La raíz tiene que existir: el motor nunca la crea (si no está, el
    /// dispositivo no está). La misma raíz es el mismo destino mientras siga conectado, o si vuelve con su
    /// marca de sesión; otro dispositivo en esa ruta es otro destino.
    /// </summary>
    /// <param name="data">
    /// Lo que se sabe del dispositivo (opcional): si es una memoria, copia aislada mientras no se diga otra cosa; y su
    /// identidad lo reconoce sin marca si vuelve en otra ruta.
    /// </param>
    public async Task<CopyTarget> AddTargetAsync(string root, TargetConfig? config = null, DeviceData? data = null)
    {
        return Target(await _recognizer.AddAsync(root, config ?? new TargetConfig(), data ?? DeviceData.Unknown).ConfigureAwait(false));
    }

    /// <summary>
    /// Registra un destino que no es una carpeta de este equipo (un celular, un disco de otro equipo) con quien sabe hablarle. Si vuelve
    /// con otra conexión, se registra otra vez: es el mismo destino.
    /// </summary>
    public async Task<CopyTarget> AddTargetAsync(ITargetDriver driver, TargetConfig? config = null, DeviceData? data = null)
    {
        ArgumentNullException.ThrowIfNull(driver);
        return Target(await _recognizer.AddAsync(driver, config ?? new TargetConfig(), data ?? DeviceData.Unknown).ConfigureAwait(false));
    }

    /// <summary>
    /// Se puede copiar desde un aparato que no es una carpeta (un celular), por las rutas de dentro de su raíz, sin que sea un destino. Solo copiar:
    /// de él no se quita nada, y si se va, se le espera solo si dice que vuelve (<see cref="DriverAbilities.ComesBack"/>).
    /// </summary>
    public void Connect(ITargetDriver source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _parts.Devices.Know(source);
    }

    /// <summary>Los destinos registrados, en orden de alta (sin los retirados).</summary>
    public async Task<IReadOnlyList<CopyTarget>> TargetsAsync() =>
        [.. (await _parts.Inbox.AskAsync(new ListTargets()).ConfigureAwait(false)).Select(Target)];

    /// <summary>El destino de un id (el que traen los eventos).</summary>
    public CopyTarget Target(TargetId id) => new(id, _parts.Inbox, _jobs, _parts.Disk, _parts.Devices);

    /// <summary>
    /// La lectura de un disco de origen, para pausarla, cancelarla, darle ayuda o cambiarla a otro. El disco, como sale
    /// en <see cref="EngineSnapshot.Readers"/>: su raíz (<c>D:\</c>, <c>/Volumes/Series</c>).
    /// </summary>
    public CopyReader Reader(string volume)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(volume);
        return new CopyReader(volume, _parts.Inbox, _parts.Finder);
    }

    /// <summary>Copia unas rutas (ficheros o carpetas) a unos destinos. Encola y vuelve al momento.</summary>
    public CopyJob Copy(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _starter.Copy(paths, targets, options ?? new CopyOptions());
    }

    /// <summary>
    /// Copia cada fichero a un sitio que ya se decidió, sin recorrer carpetas ni aplicar estructura, filtro ni repetidos: también los ocultos
    /// y los vacíos. Es para quien elige él los nombres (un explorador). Una ruta a la que ya va otro se omite.
    /// </summary>
    public CopyJob CopyFiles(IReadOnlyList<PlacedFile> files, CopyOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _starter.CopyFiles(files, options ?? new CopyOptions());
    }

    /// <summary>Lo que haría una tirada, sin hacerla.</summary>
    public DropPreview Preview => new(_starter, _parts.Preview, _parts.Placer);

    /// <summary>
    /// La sesión tal como está, para guardarla con nombre (<see cref="SavedSession.Write(string)"/>). Null si no hay nada
    /// que recordar.
    /// </summary>
    public async Task<SavedSession?> SessionAsync() =>
        (await _parts.Inbox.AskAsync(new CollectSession()).ConfigureAwait(false)).Build(_time.GetUtcNow());

    /// <summary>
    /// Sigue una sesión guardada: una tirada con lo que faltaba y otra por cada cosa que no se llegó a recorrer. Cada disco vuelve con lo que tenía; el que no
    /// esté espera desconectado y sigue solo cuando aparezca. Lo que ya está completo no se vuelve a copiar.
    /// </summary>
    public Task<IReadOnlyList<CopyJob>> RestoreAsync(SavedSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return new SessionRestorer(_parts.Probes, _parts.Devices, _jobs, _recycles).RestoreAsync(session);
    }

    /// <summary>
    /// Da a otros destinos lo mismo que tiene <paramref name="from"/> en la sesión (lo entregado y lo que va
    /// en camino), en las mismas rutas. Se lee siempre del origen original, nunca de <paramref name="from"/>:
    /// lo que ya no esté allí cuenta como fallo. Lo cancelado y lo fallido no se clona. Clonar solo copia.
    /// </summary>
    public Task<CopyJob> CloneAsync(CopyTarget from, IReadOnlyList<CopyTarget> to, CopyOptions? options = null)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _starter.CloneAsync(from, to, options ?? new CopyOptions());
    }

    /// <summary>
    /// Cómo está todo ahora: cada destino con lo que hay, lo que falta, su velocidad, su espacio y lo que copia. Para
    /// pintar una interfaz cada medio segundo o así.
    /// </summary>
    public async Task<EngineSnapshot> SnapshotAsync() =>
        (await _parts.Inbox.AskAsync(new TakePhoto()).ConfigureAwait(false)).Build(Memory.InUse, _parts.Memory.SharedRam, _parts.Faults.Now);

    /// <summary>Pausa general: todo para en el acto. Al quitarla, cada destino vuelve a lo que tenía.</summary>
    public void PauseAll() => _parts.Inbox.Post(new PauseAll());

    /// <summary>Quita la pausa general.</summary>
    public void ResumeAll() => _parts.Inbox.Post(new ResumeAll());

    /// <summary>Cambia cuánto puede durar una pausa (<see cref="EngineOptions.PauseLimit"/>). Las que ya hay cuentan desde ahora.</summary>
    public void SetPauseLimit(TimeSpan? limit) => _parts.Inbox.Post(new SetPauseLimit(EngineOptions.CheckPauseLimit(limit)));

    /// <summary>Si hay pausa general.</summary>
    public Task<bool> IsPausedAsync() => _parts.Inbox.AskAsync(new GetPaused(null));

    /// <summary>
    /// Cancela un fichero hacia su destino; los demás destinos siguen. Si se escribía, termina como cancelado
    /// después de quitar su parcial. Contesta si estaba vivo.
    /// </summary>
    public Task<bool> CancelFileAsync(TransferId transfer) => _parts.Inbox.AskAsync(new CancelTransfer(transfer));

    /// <summary>Su memoria: verla y cambiarla.</summary>
    public EngineMemory Memory => new(_parts.Inbox, _parts.Blocks);

    /// <summary>Lo que se deja escrito en los aparatos, junto a su marca.</summary>
    public DeviceNotes Notes => new(_parts.Probes, _parts.Devices);

    /// <summary>En qué disco está una ruta completa: su raíz, como en <see cref="Reader"/>. El de uno que no está es donde se montaría.</summary>
    public string VolumeOf(string path) => _parts.Volumes.RootOf(path);

    /// <summary>Lo que mide y le queda al disco de esa ruta. Null si no se sabe.</summary>
    public DiskSpace? SpaceOf(string path) => _parts.Space.SpaceOf(path);

    /// <summary>
    /// Mover y borrar en el disco de esa ruta, con las rarezas de cada uno ya resueltas (en exFAT, un Mac no borra un nombre con acentos
    /// por el que él mismo lista). Null si ese aparato no se deja. No avisa a nadie: en un destino, dentro de <see cref="CopyTarget.ChangeAsync"/>.
    /// </summary>
    public IDeviceTree? TreeAt(string path) => _parts.Devices.At(path).Tree;

    /// <summary>
    /// Copia un fichero aparte: no es trabajo de ningún destino, así que no sale en su lista, sus cuentas ni su historial. Llega entero o no queda
    /// nada, en lugar del que hubiera. No avisa a nadie: en un destino, dentro de <see cref="CopyTarget.ChangeAsync"/>.
    /// </summary>
    /// <param name="root">La raíz del aparato de <paramref name="destination"/>: si no está, falla.</param>
    /// <param name="wrote">Lo que lleva escrito, según avanza.</param>
    /// <exception cref="IOException">No se pudo; <see cref="Describe(Exception)"/> dice por qué.</exception>
    public Task CopyApartAsync(string source, string destination, string root, Action<long> wrote, CancellationToken cancel = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _parts.Apart.CopyAsync(source, destination, root, wrote, cancel);
    }

    /// <summary>
    /// Cierra el motor: corta lo que está en marcha (los parciales se quitan), y toda tirada termina con
    /// lo que no acabó como cancelado.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            await _parts.CloseAsync(_time).ConfigureAwait(false);
        }
    }
}
