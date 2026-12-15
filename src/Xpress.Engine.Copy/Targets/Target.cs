using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>
/// Un destino registrado en el engine: un dispositivo con su sesión. Se puede pausar y priorizar
/// en caliente. Si se desconecta, sigue aquí con su sesión hasta que vuelva o se cancele.
/// </summary>
public sealed class Target
{
    private readonly CopyEngine _engine;
    private int _priority;
    private volatile ITargetDriver _driver;
    private volatile bool _connected = true;

    internal Target(CopyEngine engine, int id, ITargetDriver driver, TargetConfig config, DeviceIdentity identity, Guid? sessionId = null)
    {
        _sessionId = sessionId ?? Guid.NewGuid();
        _engine = engine;
        Id = id;
        _driver = driver;
        Config = config;
        _writeMode = config.WriteMode;
        IndexDepth = config.IndexDepth;
        IndexSkip = config.IndexSkip;
        _hideIndexSkip = config.HideIndexSkip;
        VirtualExplorer = config.VirtualExplorer;
        Identity = identity;
        Explorer = new TargetExplorer(this);
        WorkList = new TargetWorkList(this);
        IsolatedBudget = config.Read is IsolatedRead read ? new RamBudget(read.MaxRam, read.Chunk, engine.Options.Memory.Blocks) : null;
        Speed = new TargetSpeed(engine.Clock, engine.Options.Telemetry.SpeedSamples);
        // Llega con el engine en pausa general: espera como los demás.
        PauseState = new TargetPause(engine.IsPaused);
        PauseState.SetDeleteFinishesFile(DeleteFinishesFile(_driver));
        PauseState.SetPauseFinishesFile(config.Pause == PauseAt.NextFile);
        _defaultPause = config.Pause;
    }

    /// <summary>
    /// Un dispositivo que no puede escribir en mitad de un fichero (un teléfono por MTP,
    /// <see cref="TargetDriverCapabilities.WritesAtOffset"/> = false) tiene la subida en curso abierta:
    /// un borrado en él espera a que termine ese fichero (no puede ir antes), así que no lo para a medias.
    /// </summary>
    private static bool DeleteFinishesFile(ITargetDriver driver) => !driver.Capabilities.WritesAtOffset;

    private volatile PauseAt _defaultPause;

    /// <summary>
    /// Cuándo se para al pausarlo si no se dice otra cosa, también con la pausa general
    /// (<see cref="TargetConfig.Pause"/>). Se puede cambiar en marcha.
    /// </summary>
    public PauseAt DefaultPause
    {
        get => _defaultPause;
        set
        {
            _defaultPause = value;
            PauseState.SetPauseFinishesFile(value == PauseAt.NextFile);
        }
    }

    /// <summary>Id del destino en este engine (el <c>TargetId</c> de eventos y fotos).</summary>
    public int Id { get; }

    private Guid _sessionId;

    /// <summary>
    /// Su sesión: la de su marca en el dispositivo. Cambia solo con <see cref="ResetSession"/>.
    /// </summary>
    public Guid SessionId { get => _sessionId; internal set => _sessionId = value; }

    /// <summary>
    /// Empieza una sesión nueva en este dispositivo: id nuevo, lo entregado y los contadores de la sesión
    /// se olvidan (los ficheros siguen en el dispositivo) y la marca se reescribe con el id nuevo. Se
    /// niega mientras copia o tiene ficheros esperando (lo fallido y lo que no cabe siguen en la lista).
    /// Devuelve el id nuevo.
    /// </summary>
    public Guid ResetSession() => _engine.ResetSession(this);

    /// <summary>Dónde se escribe. Puede cambiar si el dispositivo vuelve con otra ruta.</summary>
    public string Root => _driver.Root;

    /// <summary>
    /// Cómo se habla con el dispositivo: <see cref="FileSystemTargetDriver"/> para una carpeta, o el que
    /// dio el cliente. Cambia si el dispositivo vuelve con otra ruta o con otro driver.
    /// </summary>
    public ITargetDriver Driver => _driver;

    /// <summary>El engine al que pertenece (para sus fachadas).</summary>
    internal CopyEngine Engine => _engine;

    /// <summary>
    /// El explorador de este dispositivo: mirar, buscar, vigilar, crear, renombrar y borrar, y su
    /// índice. Hace E/S: fuera del hilo de la interfaz.
    /// </summary>
    public TargetExplorer Explorer { get; }

    /// <summary>
    /// Su lista de trabajo: lo que copia, espera, falló o no cabe («No caben»), y cómo cambiarla
    /// (cancelar, quitar, copiar primero, reintentar, volver a encolar).
    /// </summary>
    public TargetWorkList WorkList { get; }

    /// <summary>Su configuración al registrarse.</summary>
    public TargetConfig Config { get; }

    private volatile IndexDepth _indexDepth;
    private volatile WriteMode _writeMode;

    /// <summary>
    /// Modo de escritura efectivo. Empieza en el de <see cref="Config"/> y se puede cambiar en
    /// caliente con <see cref="SetWriteMode"/>; vale para los ficheros que se abran desde entonces.
    /// </summary>
    public WriteMode WriteMode => _writeMode;

    /// <summary>
    /// Cambia el modo de escritura para los próximos ficheros. Lo decide el cliente, por ejemplo
    /// al recibir <see cref="ReasonCode.UnbufferedNotSupported"/> de una carpeta de red. Sin caché
    /// exige un trozo alineado: si no lo está, lanza como <see cref="CopyEngine.AddTarget(string, TargetConfig?, DeviceIdentity?)"/>.
    /// </summary>
    public void SetWriteMode(WriteMode mode)
    {
        if (mode == _writeMode) return;
        _engine.ValidateWriteMode(Config with { WriteMode = mode }, Driver.Capabilities);
        _writeMode = mode;
    }

    /// <summary>
    /// Profundidad de indexado efectiva. Se puede cambiar en caliente
    /// (<see cref="TargetExplorer.SetIndexDepth"/>); el índice se rehace con la nueva.
    /// </summary>
    internal IndexDepth IndexDepth
    {
        get => _indexDepth;
        set => _indexDepth = value;
    }

    private volatile IReadOnlyList<string> _indexSkip = [];

    /// <summary>Carpetas que el recorrido de fondo no indexa (<see cref="TargetConfig.IndexSkip"/>); se cambia con <see cref="TargetExplorer.SetIndexSkip"/>.</summary>
    internal IReadOnlyList<string> IndexSkip
    {
        get => _indexSkip;
        set => _indexSkip = value;
    }

    private volatile bool _hideIndexSkip;

    /// <summary>¿El explorador oculta las carpetas que no se indexan? (<see cref="TargetConfig.HideIndexSkip"/>).</summary>
    internal bool HideIndexSkip
    {
        get => _hideIndexSkip;
        set => _hideIndexSkip = value;
    }

    private volatile bool _virtualExplorer;

    /// <summary>¿Se explora desde la memoria? (<see cref="TargetConfig.VirtualExplorer"/>).</summary>
    internal bool VirtualExplorer
    {
        get => _virtualExplorer;
        set => _virtualExplorer = value;
    }

    /// <summary>Datos opcionales del dispositivo que dio el cliente (para reconocerlo y para estadísticas).</summary>
    public DeviceIdentity Identity { get; }

    /// <summary>
    /// Datos libres del cliente (nombre, tipo, cliente…) que se anotan con cada fichero en el
    /// historial del día. No cuentan para reconocer el dispositivo. Se pueden cambiar en marcha.
    /// </summary>
    public IReadOnlyDictionary<string, string> Labels { get; set; } = new Dictionary<string, string>();

    /// <summary>
    /// Alias opcional del destino (Pepe, Ana…) que el cliente enseña en lugar del nombre del dispositivo.
    /// Se guarda en mayúsculas («ana» es ANA). Null o vacío: sin alias. Se puede cambiar en marcha, va en la foto y en el diario, y no cuenta
    /// para reconocer el dispositivo.
    /// </summary>
    public string? Alias
    {
        get => _alias;
        set => _alias = NormalizeAlias(value);
    }

    private volatile string? _alias;

    /// <summary>Cómo queda un alias: sin espacios a los lados y en mayúsculas; vacío es null.</summary>
    public static string? NormalizeAlias(string? alias) =>
        string.IsNullOrWhiteSpace(alias) ? null : alias.Trim().ToUpperInvariant();


    /// <summary>False mientras el dispositivo está desconectado: su trabajo espera, sin gastar reintentos.</summary>
    public bool IsConnected => _connected;

    /// <summary>¿Está la raíz del destino? Si no, el dispositivo se desconectó.</summary>
    internal bool RootExists => _engine.DeviceProbe.RootExists(this);

    /// <summary>
    /// Reengancha a mano un destino desconectado, opcionalmente en otra ruta (para los casos que el
    /// engine no puede decidir solo).
    /// </summary>
    public void Reconnect(string? newRoot = null) => _engine.ReconnectManually(this, newRoot);

    /// <summary>Cancela todo lo pendiente de este destino (también si está desconectado). El destino sigue registrado.</summary>
    public void Cancel() => _engine.CancelTarget(this);


    /// <summary>Mayor número = se atiende antes en el lector compartido.</summary>
    public int Priority
    {
        get => Volatile.Read(ref _priority);
        set { Volatile.Write(ref _priority, value); _engine.Kick(); }
    }

    /// <summary>
    /// No trabaja: pausado él, o el engine entero (<see cref="CopyEngine.Pause"/>). Con
    /// <see cref="PauseAt.NextFile"/> ya cuenta como pausado mientras termina lo que tiene en curso.
    /// </summary>
    public bool IsPaused => PauseState.ShownPaused;

    /// <summary>
    /// Pausado con <see cref="PauseAt.NextFile"/> y aún terminando lo que tenía en curso: cuando acabe,
    /// no empezará otro.
    /// </summary>
    public bool IsPausing => PauseState.ShownPausing(Work.Running.Count > 0);

    /// <summary>Pausado él (no por la pausa general): sigue pausado al continuar el engine.</summary>
    public bool IsPausedByItself => PauseState.ByItself;

    /// <summary>
    /// Pausa este destino. Con <see cref="PauseAt.Now"/> (por defecto): si lee aislado, se queda en el
    /// mismo byte; si lee compartido y su cola se llena mientras está pausado, se suelta del fichero en
    /// curso para no frenar a los demás y lo copiará entero al continuar. Con
    /// <see cref="PauseAt.NextFile"/>: termina enteros los ficheros que tiene en curso y no empieza otro.
    /// Sin decirlo, el de <see cref="DefaultPause"/>.
    /// </summary>
    public void Pause(PauseAt? at = null)
    {
        at ??= DefaultPause;
        if (at == PauseAt.NextFile) PauseState.PauseAtNextFile();
        else PauseState.PauseNow();
    }

    /// <summary>Continúa este destino. Con el engine en pausa general, espera a que continúe.</summary>
    public void Resume()
    {
        if (PauseState.Resume()) _engine.Kick();
    }

    /// <summary>El estado de pausa del destino: su único dueño.</summary>
    internal TargetPause PauseState { get; }
    internal bool IsIsolated => Config.Read is IsolatedRead;

    /// <summary>Puede recibir trabajo ahora: ni pausado ni desconectado.</summary>
    internal bool CanWork => _connected && PauseState.CanStartFile;

    internal void SetConnected(bool connected) => _connected = connected;

    /// <summary>
    /// Se cancela cuando el dispositivo se da por desconectado: corta la E/S en curso hacia él, así
    /// ningún fichero se queda abierto (y bloqueado) esperando a un dispositivo que ya no está.
    /// Se renueva al reconectar. Bajo Sync.
    /// </summary>
    internal CancellationTokenSource Offline { get; set; } = new();

    /// <summary>
    /// ¿Responde el dispositivo? La raíz existe y se puede leer. Un dispositivo que se acaba de
    /// desconectar puede seguir «existiendo» un momento, pero ya no deja leerla.
    /// </summary>
    internal bool Responds() => _engine.DeviceProbe.Responds(this);

    /// <summary>
    /// Quita de lo entregado esas rutas (o lo de dentro, si son carpetas) sin tocar el dispositivo: para
    /// lo que ya no está y no se puede borrar (por ejemplo, con el dispositivo desconectado). Deja de
    /// contar y va al historial como borrado fuera de la app. Lo que se está copiando ahí no se toca.
    /// Devuelve cuántas entregas quitó.
    /// </summary>
    public int ForgetDelivered(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return _engine.ForgetDelivered(this, paths, ReasonCode.DeletedOutside);
    }

    /// <summary>Su velocidad: la actualiza el bucle de telemetría.</summary>
    internal TargetSpeed Speed { get; }
    internal void SetDriver(ITargetDriver driver)
    {
        _driver = driver;
        PauseState.SetDeleteFinishesFile(DeleteFinishesFile(driver));
    }


    /// <summary>Su trabajo tal como lo lleva el núcleo (bajo <see cref="CopyEngine.Sync"/>).</summary>
    internal TargetWork Work { get; } = new();

    /// <summary>Unos cuantos ficheros entregados (prueba de identidad), copiados bajo el candado del núcleo.</summary>
    internal List<(string Relative, long Length)> DeliveredSample()
    {
        lock (_engine.Sync) return [.. Work.Deliveries.Sample];
    }

    /// <summary>Su marca de sesión.</summary>
    internal TargetMarker Marker { get; } = new();
    /// <summary>
    /// Lo entregado a este destino en la sesión: cada fichero una sola vez, con cuántas veces se
    /// copió. Es la base para estadísticas y cobros.
    /// </summary>
    public IReadOnlyList<DeliveredFile> GetDelivered()
    {
        lock (_engine.Sync) return [.. Work.Deliveries.All];
    }

    /// <summary>RAM de lectura aislada de este destino (su tope dura más que cada escritor).</summary>
    internal RamBudget? IsolatedBudget { get; }

}
