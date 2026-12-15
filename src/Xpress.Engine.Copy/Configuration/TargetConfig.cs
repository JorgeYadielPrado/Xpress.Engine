namespace Xpress.Engine.Copy;

/// <summary>Cómo lee un destino: compartiendo el lector del origen o con un lector propio.</summary>
public abstract record ReadStrategy;

/// <summary>Lee del lector compartido del origen. El tamaño de trozo lo fija el origen.</summary>
/// <param name="MaxRam">
/// RAM compartida que puede tener este destino esperando a ser escrita. Mientras la tenga ocupada,
/// el lector sigue leyendo para los demás destinos y a este le llega lo siguiente después. En
/// <see cref="MemoryMode.Bounded"/> además acota la cola del fichero que se está leyendo.
/// <c>null</c>: se usa <see cref="MemoryOptions.ProcessRam"/>.
/// </param>
public sealed record SharedRead(long? MaxRam = null) : ReadStrategy;

/// <summary>Lee el origen por su cuenta, con su propio trozo y su propio tope de RAM.</summary>
public sealed record IsolatedRead(long Chunk, long MaxRam) : ReadStrategy;

/// <summary>Atajos para crear estrategias de lectura con valores por defecto.</summary>
public static class Read
{
    /// <summary>Lectura compartida. Por defecto, cada destino puede ocupar <see cref="MemoryOptions.ProcessRam"/>.</summary>
    public static SharedRead Shared(long? maxRam = null) => new(maxRam);

    /// <summary>Lectura aislada. Por defecto trozo de 2 MB y 200 MB de RAM, como Xpress.</summary>
    public static IsolatedRead Isolated(long? chunk = null, long? maxRam = null) =>
        new(chunk ?? 2.MB(), maxRam ?? 200.MB());
}

/// <summary>
/// Cómo escribe un destino. Lo elige el cliente al configurar el dispositivo, como en el Copier
/// (que escribe sin búfer en los discos y con búfer en el resto).
/// </summary>
public enum WriteMode
{
    /// <summary>Con la caché de disco del sistema. Funciona en cualquier destino.</summary>
    Buffered,

    /// <summary>
    /// Sin la caché de disco del sistema: lo escrito no se queda también en la caché, que con muchos
    /// dispositivos a la vez compite con todo lo demás. Escribe en bloques alineados a
    /// 4096 bytes y al final recorta al tamaño real.
    /// Windows: FILE_FLAG_NO_BUFFERING · Linux: O_DIRECT · macOS: F_NOCACHE.
    /// </summary>
    Unbuffered,
}

/// <summary>Qué se comprueba de un fichero antes de darle su nombre final.</summary>
public enum VerifyMode
{
    /// <summary>No se comprueba nada.</summary>
    None,
    /// <summary>Comprueba que el tamaño final coincide con el origen.</summary>
    Size,
}

/// <summary>
/// Cuánto indexa un dispositivo para el explorador. El recorrido se hace de fondo y con pausas
/// mientras el destino escribe; nunca quita velocidad a la copia. Lo que se visita siempre se lee,
/// aunque esté por debajo de la profundidad: esto solo limita el recorrido anticipado.
/// </summary>
public enum IndexDepth
{
    /// <summary>No se indexa: cada visita lee el disco.</summary>
    Off = 0,

    /// <summary>Solo la raíz (el primer nivel visible). Por defecto.</summary>
    Root = 1,

    /// <summary>La raíz y un nivel más de carpetas.</summary>
    Two = 2,

    /// <summary>Todo el dispositivo, poco a poco. Solo se elige a mano.</summary>
    Full = -1,
}

/// <summary>Profundidad efectiva como niveles de carpeta (raíz = 0).</summary>
internal static class IndexDepthExtensions
{
    public static int MaxFolderDepth(this IndexDepth depth) => depth switch
    {
        IndexDepth.Root => 0,
        IndexDepth.Two => 1,
        IndexDepth.Full => int.MaxValue,
        _ => -1,
    };
}

/// <summary>Configuración de un destino. Solo se escribe lo que se quiere cambiar.</summary>
public sealed record TargetConfig
{
    /// <summary>Cómo lee el origen: <see cref="Copy.Read.Shared"/> (por defecto) o <see cref="Copy.Read.Isolated"/>.</summary>
    public ReadStrategy Read { get; init; } = Xpress.Engine.Copy.Read.Shared();
    /// <summary>Cómo escribe (<see cref="Copy.WriteMode.Buffered"/> por defecto). Se cambia en caliente con <see cref="Target.SetWriteMode"/>.</summary>
    public WriteMode WriteMode { get; init; } = WriteMode.Buffered;
    /// <summary>Qué se comprueba antes de renombrar el <c>.xpart</c> (<see cref="VerifyMode.Size"/> por defecto).</summary>
    public VerifyMode Verify { get; init; } = VerifyMode.Size;

    /// <summary>
    /// Cuándo se para al pausarlo si no se dice otra cosa (<see cref="Target.Pause"/>), también con la
    /// pausa general. Por defecto <see cref="PauseAt.Now"/>: se queda en el mismo byte y, al continuar,
    /// sigue desde ahí. En un dispositivo que no puede escribir a mitad de fichero (un teléfono por MTP,
    /// <see cref="TargetDriverCapabilities.WritesAtOffset"/> = false) eso deja la subida abierta y el
    /// dispositivo ocupado mientras dura la pausa (otros programas no pueden usarlo, y crear, renombrar o
    /// borrar en él esperan a que continúe). Con <see cref="PauseAt.NextFile"/> termina el fichero en curso
    /// y lo suelta: tarda más en pararse, pero queda libre. Se cambia en marcha con <see cref="Target.DefaultPause"/>.
    /// </summary>
    public PauseAt Pause { get; init; } = PauseAt.Now;

    /// <summary>
    /// Cuánto indexa el explorador para este dispositivo. Por defecto solo la raíz; recorrer todo
    /// (<see cref="IndexDepth.Full"/>) es una decisión manual, porque recorre el dispositivo entero.
    /// </summary>
    public IndexDepth IndexDepth { get; init; } = IndexDepth.Root;

    /// <summary>
    /// Carpetas (rutas dentro del destino, con «/») que el recorrido de fondo no indexa, ni lo de dentro:
    /// por ejemplo «Android» en un celular. Entrar en ellas desde el explorador sí las lee. Por defecto, ninguna.
    /// </summary>
    public IReadOnlyList<string> IndexSkip { get; init; } = [];

    /// <summary>
    /// El explorador tampoco enseña las carpetas de <see cref="IndexSkip"/> (salvo con copias de la app
    /// dentro, o si se piden con <c>showSkipped</c>). Solo cambia lo que se ve: no rehace el índice.
    /// Por defecto, no.
    /// </summary>
    public bool HideIndexSkip { get; init; }

    /// <summary>
    /// Explorador virtual: lo indexado más lo que hace la propia app (copiar, borrar, renombrar, crear).
    /// Navegar sale de la memoria, no se relee nada de fondo ni se buscan cambios de fuera; el
    /// dispositivo solo se lee en la carpeta donde se entra si aún no se conoce. Facilita navegar y
    /// evita bloqueos, sobre todo en un celular (una sola operación a la vez). Por defecto, no.
    /// </summary>
    public bool VirtualExplorer { get; init; }

    /// <summary>
    /// Escribe en la raíz del dispositivo un fichero oculto con el id de la sesión antes del primer
    /// fichero, para reconocerlo con certeza si se desconecta y vuelve (aunque cambie de ruta o lo
    /// sustituya otro en la misma). Se queda al terminar: vale lo que diga
    /// <see cref="EngineOptions.SessionMarkerValidity"/>. Activada por defecto.
    /// </summary>
    public bool SessionMarker { get; init; } = true;

    /// <summary>
    /// Re-encola sola la lista «No caben» cuando puede haber sitio nuevo en el destino (se borró algo en
    /// él, desde la app o desde fuera; se reconectó; terminó su trabajo): entra en orden lo primero de
    /// la lista que ya cabe, y se corta en el primero que siga sin caber. Activado por defecto; apagado,
    /// solo con <see cref="TargetWorkList.RequeueNoRoom"/>.
    /// </summary>
    public bool AutoRequeueNoRoom { get; init; } = true;

    /// <summary>
    /// Cómo copia este destino los ficheros pequeños (hasta <see cref="SmallFileLimit"/>). Por defecto
    /// <see cref="SmallFileCopy.Direct"/>, como la suite: el destino copia él mismo cada uno, entero y de
    /// uno en uno, sin pasar por el lector. Con <see cref="SmallFileCopy.Shared"/>, como los grandes.
    /// Solo cuenta en discos compartidos: los teléfonos y las memorias aisladas leen y escriben siempre por
    /// su cuenta, a trozos.
    /// </summary>
    public SmallFileCopy SmallFiles { get; init; } = SmallFileCopy.Direct;

    /// <summary>Hasta qué tamaño un fichero es pequeño, para <see cref="SmallFiles"/> y para escribirse con caché. Por defecto 1 MB.</summary>
    public long SmallFileLimit { get; init; } = 1.MB();

    /// <summary>
    /// Comprueba esta configuración sin añadir el destino: devuelve el código del primer problema, o
    /// null si vale. Es lo mismo que mira <see cref="CopyEngine.AddTarget(string, TargetConfig?, DeviceIdentity?)"/>, salvo
    /// lo que depende del driver (lo que sabe hacer) y del engine (el trozo compartido para
    /// <see cref="WriteMode.Unbuffered"/>).
    /// </summary>
    public MessageCode? Validate()
    {
        if (SmallFileLimit <= 0) return MessageCode.SmallFileLimitOutOfRange;
        return Read switch
        {
            SharedRead { MaxRam: <= 0 } => MessageCode.SharedMaxRamPositive,
            IsolatedRead isolated when isolated.Chunk <= 0 || isolated.Chunk > int.MaxValue / 2 => MessageCode.IsolatedChunkOutOfRange,
            IsolatedRead isolated when isolated.Chunk > isolated.MaxRam => MessageCode.IsolatedChunkTooBig,
            null => MessageCode.ReadRequired,
            _ => null,
        };
    }
}

/// <summary>Cómo copia un destino los ficheros pequeños (<see cref="TargetConfig.SmallFiles"/>).</summary>
public enum SmallFileCopy
{
    /// <summary>
    /// Como la suite: el destino copia él mismo cada fichero pequeño del origen a su <c>.xpart</c> (el
    /// sistema copia: en Windows, <c>CopyFileEx</c>), comprueba el tamaño y lo renombra. Uno tras otro,
    /// en el orden de la cola. No pasa por el lector compartido ni ocupa RAM del engine, así que
    /// varios destinos leen el mismo origen a la vez. No se asegura cada fichero en el disco antes de
    /// renombrarlo: es lo que lo hace rápido en discos mecánicos, y un apagón a mitad puede dejar el
    /// último con su nombre sin estar entero. Solo en destinos compartidos con driver de disco; los
    /// teléfonos y las memorias aisladas copian siempre por su propio camino.
    /// </summary>
    Direct,

    /// <summary>
    /// Como los grandes: por el lector compartido (una lectura para todos los destinos), y cada fichero
    /// se asegura en el disco antes de renombrarlo.
    /// </summary>
    Shared,
}
