namespace Xpress.Engine.Copy;

/// <summary>Tamaños legibles: <c>7.MB()</c>, <c>1.GB()</c>.</summary>
public static class SizeExtensions
{
    /// <summary><paramref name="value"/> kilobytes en bytes.</summary>
    public static long KB(this int value) => value * 1024L;
    /// <summary><paramref name="value"/> megabytes en bytes.</summary>
    public static long MB(this int value) => value * 1024L * 1024L;
    /// <summary><paramref name="value"/> gigabytes en bytes.</summary>
    public static long GB(this int value) => value * 1024L * 1024L * 1024L;
}

/// <summary>
/// Qué hace el lector compartido cuando un destino va lento a mitad de fichero.
/// </summary>
public enum MemoryMode
{
    /// <summary>
    /// El lector no espera a ningún destino: la cola de cada uno no tiene tope y solo limita el
    /// presupuesto compartido. Los rápidos se adelantan; la RAM puede subir hasta el presupuesto.
    /// Es el comportamiento anterior.
    /// </summary>
    Throughput,

    /// <summary>
    /// Como el Copier: cada destino tiene una cola acotada por fichero. Si el fichero cabe en la RAM
    /// libre (y <see cref="MemoryOptions.LimitRam"/> está apagado) se encola entero y el lector no
    /// espera a ese destino; si no cabe, o se limita la RAM, la cola es
    /// <see cref="MemoryOptions.ProcessRam"/> + <see cref="MemoryOptions.ExtraRam"/> y el lector se
    /// para en el destino más lento de ese fichero. La RAM es predecible. Es el modo por defecto.
    /// </summary>
    Bounded,
}

/// <summary>
/// Dónde viven los búferes de los bloques de copia.
/// </summary>
public enum BlockMemory
{
    /// <summary>
    /// Arrays del runtime (<c>byte[]</c>) en el heap del GC. Para devolver la RAM al sistema, el
    /// engine fuerza una recolección completa con compactación al vaciar el pool. Es el modo por defecto.
    /// </summary>
    Managed,

    /// <summary>
    /// Memoria nativa alineada a 4 KB, fuera del heap del GC: se libera en el acto al vaciar el pool,
    /// sin recolección forzada. Los datos que recibe un <see cref="ITargetPart"/> solo son válidos
    /// durante la llamada.
    /// </summary>
    Native,
}

/// <summary>
/// Opciones globales del engine. Todo tiene un valor por defecto pensado para PCs modestos: solo se
/// escribe lo que se quiere cambiar, también dentro de un grupo
/// (<c>new EngineOptions { Memory = new() { LimitRam = true }, Storage = new() { HistoryDir = dir } }</c>).
/// </summary>
public sealed record EngineOptions
{
    /// <summary>Memoria de la copia (<see cref="MemoryOptions"/>).</summary>
    public MemoryOptions Memory { get; init; } = new();

    /// <summary>El explorador de los destinos (<see cref="ExplorerOptions"/>).</summary>
    public ExplorerOptions Explorer { get; init; } = new();

    /// <summary>Velocidad y ETA (<see cref="TelemetryOptions"/>).</summary>
    public TelemetryOptions Telemetry { get; init; } = new();

    /// <summary>Diario e historial en el disco (<see cref="StorageOptions"/>).</summary>
    public StorageOptions Storage { get; init; } = new();

    /// <summary>
    /// Tamaño de trozo de los lectores compartidos (uno por volumen de origen). Es el mismo para
    /// todos sus destinos compartidos. Por defecto 7 MB, como Xpress.
    /// </summary>
    public long SharedChunk { get; init; } = 7.MB();

    /// <summary>
    /// Plazo de cada operación de E/S de un fichero (abrir, leer o escribir un trozo, volcar, sellar,
    /// renombrar): si no responde en este tiempo, se abandona y el intento cuenta como reintento. El motor
    /// nunca se queda esperando un disco colgado. El volcado final tiene además margen por lo que queda
    /// por volcar (512 KB/s). Las esperas que no son E/S (RAM, pausa, turno) no tienen plazo. Por defecto
    /// 2 min; tiene que ser positivo.
    /// </summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Cuánto vale la marca de sesión de un dispositivo para una sesión que este engine ya no tiene (otro
    /// arranque): dentro de este plazo, el dispositivo vuelve con esa sesión (<see cref="SessionFound"/>);
    /// pasado, entra como nuevo y su marca se reescribe. Una sesión viva en el engine siempre reconoce su
    /// marca, sea cual sea su edad. Por defecto 24 h.
    /// </summary>
    public TimeSpan SessionMarkerValidity { get; init; } = TimeSpan.FromHours(24);

    /// <summary>
    /// Copiar ficheros vacíos (0 bytes). Por defecto no, como el Copier: suelen ser restos o
    /// marcadores. No se descartan en silencio: cada uno se omite con el motivo «fichero vacío».
    /// </summary>
    public bool CopyEmptyFiles { get; init; }

    /// <summary>
    /// Idioma de los textos del engine: razones de los eventos, resultados y mensajes de excepción.
    /// Hay inglés y español (<c>es</c>); otra cultura usa la más cercana o el inglés. Por defecto
    /// (null), inglés, sea cual sea el idioma del sistema. Los eventos llevan además un
    /// <see cref="ReasonCode"/> estable para traducir por cuenta propia. Lo que se valida sin engine
    /// (constructores de <see cref="Structure"/>, <see cref="MemoryPresets.Label(MemoryPreset)"/>) sigue
    /// <see cref="System.Globalization.CultureInfo.CurrentUICulture"/>, como la BCL. Una app con
    /// <c>InvariantGlobalization</c> necesita <c>PredefinedCulturesOnly=false</c> para crear <c>es</c>.
    /// </summary>
    public System.Globalization.CultureInfo? Culture { get; init; }

    /// <summary>
    /// Comprueba estas opciones sin crear nada: devuelve el código del primer problema, o null si valen.
    /// Es lo mismo que mira <see cref="CopyEngine.Create(EngineOptions?, EngineServices?)"/>, salvo lo
    /// que depende del equipo (con la RAM automática, que el trozo quepa en ella), que se sabe al crear.
    /// </summary>
    public MessageCode? Validate()
    {
        if (SharedChunk <= 0 || SharedChunk > int.MaxValue / 2) return MessageCode.SharedChunkOutOfRange;
        if (StallTimeout <= TimeSpan.Zero) return MessageCode.StallTimeoutPositive;
        return Memory.Validate() ?? Telemetry.Validate();
    }
}

/// <summary>Memoria de la copia: cuánta RAM se usa para repartir lo leído y cómo (<see cref="EngineOptions.Memory"/>).</summary>
public sealed record MemoryOptions
{
    /// <summary>
    /// RAM para el reparto compartido (todos los orígenes): los bloques leídos que esperan a que
    /// cada destino los escriba. Es un techo explícito, no una medición. <c>null</c> (por defecto)
    /// significa automático: la RAM total que ve el runtime menos <see cref="MemoryOptions.KeepFreeRam"/>. Se fija
    /// al crear el engine; para cambiarlo hay que crear otro.
    /// </summary>
    public long? SharedRam { get; init; }

    /// <summary>
    /// Nivel de memoria con el que se crea el engine. <see cref="MemoryPreset.Basic"/> e
    /// <see cref="MemoryPreset.Balanced"/> mandan sobre <see cref="MemoryOptions.SharedRam"/>,
    /// <see cref="MemoryOptions.Mode"/>, <see cref="MemoryOptions.ProcessRam"/>, <see cref="MemoryOptions.ExtraRam"/>,
    /// <see cref="MemoryOptions.KeepFreeRam"/> y <see cref="MemoryOptions.LimitRam"/>: el engine los resuelve para la RAM del
    /// equipo. <see cref="MemoryPreset.Advanced"/> (por defecto) usa los valores explícitos de esta
    /// clase, como siempre.
    /// </summary>
    public MemoryPreset Preset { get; init; } = MemoryPreset.Advanced;

    /// <summary>
    /// Qué hace el lector con un destino lento a mitad de fichero (<see cref="MemoryOptions.Mode"/>). Por
    /// defecto <see cref="MemoryMode.Bounded"/>, como el Copier: cola acotada y RAM predecible.
    /// Con <see cref="MemoryMode.Throughput"/> los destinos rápidos se adelantan y la RAM puede
    /// subir hasta <see cref="MemoryOptions.SharedRam"/>.
    /// </summary>
    public MemoryMode Mode { get; init; } = MemoryMode.Bounded;

    /// <summary>
    /// Dónde viven los búferes de los bloques (<see cref="Copy.BlockMemory"/>). Por defecto
    /// <see cref="BlockMemory.Managed"/>. Se fija al crear el engine.
    /// </summary>
    public BlockMemory Blocks { get; init; } = BlockMemory.Managed;

    /// <summary>
    /// «Memoria RAM libre» del Copier: RAM del sistema que la copia nunca ocupa. Si la libre baja de
    /// aquí, los lectores se paran hasta que suba. Por defecto 1 GB. Se puede cambiar en marcha
    /// (<see cref="EngineMemory.KeepFreeRam"/>).
    /// </summary>
    public long KeepFreeRam { get; init; } = 1.GB();

    /// <summary>Cómo saber la RAM libre del sistema. <c>null</c> desactiva la reserva.</summary>
    public IMemoryProbe? Probe { get; init; } = Copy.MemoryProbe.Default;

    /// <summary>
    /// «Limitar RAM», como la opción global del Copier. Desactivada (por defecto), un fichero que
    /// cabe en la RAM libre se encola entero y el lector no se para por el destino; si no cabe, la
    /// cola ya se acota a <see cref="MemoryOptions.ProcessRam"/> + <see cref="MemoryOptions.ExtraRam"/>. Activada, ese tope es
    /// duro también a mitad de fichero: ningún destino pasa nunca de
    /// <see cref="MemoryOptions.ProcessRam"/> + <see cref="MemoryOptions.ExtraRam"/> y el lector espera a los destinos a los que
    /// está tirando. Gasta menos RAM, pero el lento frena más.
    /// </summary>
    public bool LimitRam { get; init; }

    /// <summary>
    /// «Memoria RAM por proceso» del Copier (512 MB por defecto): lo que un destino compartido puede
    /// tener leído y sin escribir para aceptar un fichero nuevo. Con <see cref="MemoryOptions.LimitRam"/> es además
    /// su tope duro. Un <see cref="SharedRead.MaxRam"/> del destino manda sobre este valor; el único
    /// techo global es <see cref="MemoryOptions.SharedRam"/>.
    /// </summary>
    public long ProcessRam { get; init; } = 512L * 1024 * 1024;

    /// <summary>
    /// «Memoria RAM extra por proceso» del Copier (256 MB por defecto), «para aceptar ficheros»: un
    /// destino algo por encima de <see cref="MemoryOptions.ProcessRam"/>, pero dentro de este margen, se suma a la
    /// lectura que ya van a hacer otros, en vez de esperar a que se le vuelva a leer el fichero.
    /// </summary>
    public long ExtraRam { get; init; } = 256L * 1024 * 1024;

    /// <summary>
    /// Comprueba estos valores: devuelve el código del primer problema, o null si valen. Con un
    /// <see cref="Preset"/> que no es <see cref="MemoryPreset.Advanced"/> los valores sueltos no se usan
    /// y no se miran.
    /// </summary>
    public MessageCode? Validate()
    {
        if (Preset != MemoryPreset.Advanced) return null;
        if (SharedRam is <= 0) return MessageCode.SharedRamPositive;
        if (ProcessRam <= 0) return MessageCode.ProcessRamPositive;
        if (ExtraRam < 0) return MessageCode.ExtraRamNegative;
        if (KeepFreeRam < 0) return MessageCode.KeepFreeRamNegative;
        return null;
    }
}

/// <summary>El explorador de los destinos: vigilar carpetas, su memoria y lo que se anota de lo hecho fuera de la app (<see cref="EngineOptions.Explorer"/>).</summary>
public sealed record ExplorerOptions
{
    /// <summary>
    /// Vigilar con el sistema las carpetas que se miran con <see cref="TargetExplorer.Watch"/> (FileSystemWatcher
    /// en Windows, macOS y Linux), para leerlas solo cuando cambian. Por defecto sí. Desactivado,
    /// <see cref="FolderWatch.IsWatching"/> es siempre false y quien las muestra las vuelve a leer de vez en cuando.
    /// </summary>
    public bool WatchFolders { get; init; } = true;

    /// <summary>
    /// Memoria del explorador: lo leído de cada carpeta de un destino se guarda, y lo ya visitado se
    /// muestra al instante (y se relee detrás). También lee por adelantado las subcarpetas de lo que se
    /// mira, para saber cuántos elementos tienen antes de entrar. Por defecto sí. Desactivado, cada
    /// <see cref="TargetExplorer.Browse"/> lee el disco.
    /// </summary>
    public bool Cache { get; init; } = true;

    /// <summary>
    /// Con <see cref="ExplorerOptions.Cache"/>: cuántas carpetas se recuerdan como mucho por dispositivo. Al
    /// pasarse, se olvidan las leídas hace más tiempo (nunca la raíz). Por defecto 20 000.
    /// </summary>
    public int CacheMaxFolders { get; init; } = 20_000;

    /// <summary>
    /// Con <see cref="ExplorerOptions.Cache"/>: anotar en el historial (<see cref="HistoryEvent.Deleted"/>, con
    /// motivo «Borrado fuera de la app») los ficheros que desaparecen del dispositivo sin que los borre
    /// el engine: desde el Finder, el Explorador o el propio teléfono. Con <see cref="WatchFolders"/>, un
    /// destino que es una carpeta se vigila entero (un watcher que solo escucha, sin recorrerlo): lo
    /// entregado que se borra en cualquier carpeta, abierta o no, deja de contar. Lo demás se nota al
    /// releer una carpeta. Lo que pasa con el dispositivo desconectado o el engine cerrado no se puede
    /// saber. Por defecto sí.
    /// </summary>
    public bool RecordOutsideDeletes { get; init; } = true;

    /// <summary>
    /// Con <see cref="ExplorerOptions.Cache"/>: anotar en el historial (<see cref="HistoryEvent.Copied"/>, con
    /// motivo «Copiado fuera de la app») los ficheros que aparecen en una carpeta del destino sin que
    /// los copie el engine: desde el Finder, el Explorador o el propio teléfono. Se anotan cuando dejan
    /// de crecer, con su tamaño final; un renombrado no cuenta. Por defecto sí.
    /// </summary>
    public bool RecordOutsideCopies { get; init; } = true;

    /// <summary>
    /// Con <see cref="ExplorerOptions.RecordOutsideCopies"/>: lo copiado desde fuera más pequeño que esto no se anota,
    /// para no llenar el día de miniaturas y cachés que crean los teléfonos. Por defecto 1 MB.
    /// </summary>
    public long OutsideCopyMinBytes { get; init; } = 1024 * 1024;
}

/// <summary>Cada cuánto y cómo se miden velocidad y ETA (<see cref="EngineOptions.Telemetry"/>).</summary>
public sealed record TelemetryOptions
{
    /// <summary>Cada cuánto se recalculan velocidad y ETA.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Ventana de la velocidad del momento (<see cref="TargetSnapshot.CurrentBytesPerSecond"/> y la
    /// de los lectores): lo movido en estos últimos segundos, repartido en
    /// <see cref="TelemetryOptions.SpeedSamples"/> muestras. Por defecto 3 s. La media de la sesión
    /// (<see cref="TargetSnapshot.BytesPerSecond"/>) no cambia: es la de las estadísticas y la ETA.
    /// </summary>
    public TimeSpan SpeedWindow { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Muestras de la velocidad del momento: la ventana (<see cref="TelemetryOptions.SpeedWindow"/>) se parte en
    /// muestras iguales y la velocidad es la media de las ya cerradas, como en el Copier. Por
    /// defecto 3 (de 1 s con la ventana de 3 s): el número se actualiza al cerrar cada muestra, no
    /// con cada pulso de telemetría. Antes de cerrar la primera se usa la muestra abierta, así que
    /// no hay rampa al empezar.
    /// </summary>
    public int SpeedSamples { get; init; } = 3;

    /// <summary>Comprueba estos valores: devuelve el código del primer problema, o null si valen.</summary>
    public MessageCode? Validate()
    {
        if (Interval <= TimeSpan.Zero) return MessageCode.TelemetryIntervalPositive;
        if (SpeedSamples < 1) return MessageCode.SpeedSamplesPositive;
        return null;
    }
}

/// <summary>Dónde guarda el engine su diario y su historial en el disco (<see cref="EngineOptions.Storage"/>). Por defecto, en ningún sitio.</summary>
public sealed record StorageOptions
{
    /// <summary>
    /// Diario de la sesión (<see cref="JournalSession"/>): si se indica, el engine guarda ahí lo que
    /// le queda por copiar cada vez que cambia (con un segundo de margen) y al cerrarse. Sin trabajo
    /// pendiente, lo borra. Tras un apagón, se lee con <see cref="JournalSession.Read"/> y se
    /// continúa con <see cref="CopyEngine.Restore"/>. Por defecto, ninguno.
    /// </summary>
    public string? JournalPath { get; init; }

    /// <summary>
    /// Carpeta del historial (<see cref="DayHistory"/>): si se indica, cada fichero copiado o fallido
    /// se anota ahí, un fichero por día, volcado al disco al momento. Se lee con
    /// <see cref="DayHistory.Read"/>. Por defecto, ninguno.
    /// </summary>
    public string? HistoryDir { get; init; }
}
