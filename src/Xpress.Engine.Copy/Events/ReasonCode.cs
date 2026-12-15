namespace Xpress.Engine.Copy;

/// <summary>
/// Código estable de la razón de un evento (<see cref="FileSkipped"/>, <see cref="FileRetrying"/>,
/// <see cref="FileFailed"/>, <see cref="FileRequeued"/>, <see cref="ItemFailed"/>). El texto
/// (<c>Reason</c>) sale ya traducido al idioma de <see cref="EngineOptions.Culture"/>; el código
/// sirve para que el cliente decida o traduzca por su cuenta. Los valores solo crecen.
/// </summary>
public enum ReasonCode
{
    /// <summary>Error del sistema sin código propio: la razón es su mensaje, tal cual.</summary>
    Other = 0,
    /// <summary>«No existe el origen.»</summary>
    SourceMissing,
    /// <summary>«El origen cambió durante la copia.»</summary>
    SourceChanged,
    /// <summary>«El origen es más corto de lo esperado: ¿cambió durante la copia?»</summary>
    SourceTruncated,
    /// <summary>«El origen ya no existe: '{0}'.»</summary>
    SourceGone,
    /// <summary>«Fichero vacío (0 bytes): no se copia.»</summary>
    EmptyFile,
    /// <summary>«Origen y destino son el mismo fichero.»</summary>
    SameFile,
    /// <summary>«Ya está en cola hacia este destino.»</summary>
    AlreadyQueued,
    /// <summary>«Movido a su sitio en el destino.»</summary>
    MovedInPlace,
    /// <summary>«Ya está en el destino.»</summary>
    AlreadyThere,
    /// <summary>«No hay espacio suficiente en el destino.»</summary>
    NotEnoughSpace,
    /// <summary>«No hay espacio en el destino.»</summary>
    DiskFull,
    /// <summary>«El fichero es demasiado grande para el sistema de ficheros del destino.»</summary>
    FileTooLarge,
    /// <summary>«La ruta es demasiado larga para el destino.»</summary>
    PathTooLong,
    /// <summary>«El nombre del fichero no es válido en el destino.»</summary>
    InvalidName,
    /// <summary>«Destino pausado: se copiará entero al continuar.»</summary>
    TargetPaused,
    /// <summary>«El ayudante no lo tiene igual: lo lee el lector.»</summary>
    HelperMismatch,
    /// <summary>«Dispositivo desconectado: se copiará entero al volver.»</summary>
    TargetDisconnected,
    /// <summary>«Copiar ficheros con errores.»</summary>
    RetryFailed,
    /// <summary>«Falló con el dispositivo: se vuelve a copiar.»</summary>
    DeviceFailed,
    /// <summary>«El destino '{0}' no está disponible.»</summary>
    TargetUnavailable,
    /// <summary>«Tamaño incorrecto tras copiar: {0} bytes de {1}.»</summary>
    WrongSize,
    /// <summary>«No se pudo volcar el fichero al dispositivo (errno {0}).»</summary>
    FlushFailed,
    /// <summary>«No se pudo abrir sin caché '{0}' (errno {1}).»</summary>
    UnbufferedOpenFailed,
    /// <summary>«No se pudo desactivar la caché en '{0}' (errno {1}).»</summary>
    UnbufferedSetupFailed,
    /// <summary>«No se pudo recorrer todo el origen: no se borra nada.»</summary>
    SourceIncomplete,
    /// <summary>«El destino no está conectado.»</summary>
    TargetNotConnected,
    /// <summary>«No se pudo leer el destino: {0}»</summary>
    TargetUnreadable,
    /// <summary>«El alcance sería la raíz del dispositivo: no se borra nada fuera de una carpeta.»</summary>
    RootScope,
    /// <summary>«No se pudo mover: {0}»</summary>
    MoveFailed,
    /// <summary>«No se pudo borrar: {0}»</summary>
    DeleteFailed,
    /// <summary>«Ya no existe.»</summary>
    NoLongerExists,
    /// <summary>El origen ya se movió (se quitó tras llegar a todos sus destinos).</summary>
    SourceMoved,
    /// <summary>Mover: algún destino no lo tiene completo; el origen se queda.</summary>
    MoveIncomplete,
    /// <summary>Mover: el origen cambió desde que se leyó; se queda.</summary>
    SourceChangedBeforeRemoval,
    /// <summary>Mover: no se pudo quitar el origen.</summary>
    RemoveFailed,
    /// <summary>Mover: se canceló hacia algún destino; el origen se queda.</summary>
    MoveCancelled,
    /// <summary>El dispositivo no admite escritura sin caché (<see cref="WriteMode.Unbuffered"/>), p. ej. una carpeta de red.</summary>
    UnbufferedNotSupported,
    /// <summary>El origen (p. ej. una carpeta de red) no responde: el fichero espera a que vuelva sin gastar intentos.</summary>
    SourceUnavailable,
    /// <summary>
    /// No cabe en el espacio libre del destino al encolarlo: va a la lista «No caben» de ese destino
    /// (<see cref="TargetWorkList.GetNoRoom"/>), no a fallidos. Ni él ni lo que lo sigue en la tirada se encola.
    /// </summary>
    NoRoom,
    /// <summary>
    /// El dispositivo está ocupado con otra operación (un teléfono MTP subiendo un fichero) y no hay
    /// copia reciente de lo pedido: se podrá cuando termine. Datos: el destino y el fichero en curso.
    /// </summary>
    TargetBusy,

    /// <summary>
    /// Una operación de E/S (leer o escribir un trozo, volcar, renombrar…) no respondió en su plazo
    /// (<see cref="EngineOptions.StallTimeout"/>): se abandona y el intento cuenta como reintento.
    /// Dato: el plazo en segundos.
    /// </summary>
    Stalled,

    /// <summary>
    /// Es una marca de sesión (<c>.xpress-session</c>): es del dispositivo y el motor nunca la copia.
    /// Definitivo.
    /// </summary>
    SessionMarkerNeverCopied,

    /// <summary>
    /// El dispositivo está atendiendo otra cosa (un teléfono MTP que se explora o que sube a otro
    /// almacenamiento) y no dio turno a tiempo. No es un fallo del fichero: vuelve a su cola sin gastar
    /// reintentos y espera su turno.
    /// </summary>
    DeviceBusy,

    /// <summary>Lo borraron fuera de la app (no lo borró el engine).</summary>
    DeletedOutside,

    /// <summary>Lo copiaron al destino fuera de la app.</summary>
    CopiedOutside,

    /// <summary>El teléfono no guardó el fichero ({0}: su nombre).</summary>
    PhoneNotSaved,

    /// <summary>No está esa carpeta en el teléfono ({0}).</summary>
    PhoneFolderMissing,

    /// <summary>En el teléfono ya hay algo con ese nombre ({0}).</summary>
    PhoneNameTaken,

    /// <summary>No está eso en el teléfono ({0}).</summary>
    PhoneItemMissing,

    /// <summary>No se pudo borrar en el teléfono ({0}: nombre; {1}: el error del sistema).</summary>
    PhoneDeleteFailed,

    /// <summary>El teléfono no dejó borrar ({0}).</summary>
    PhoneDeleteRefused,

    /// <summary>El teléfono no dejó borrar un objeto sin nombre conocido.</summary>
    PhoneDeleteRefusedItem,

    /// <summary>El teléfono no devolvió la carpeta creada ({0}).</summary>
    PhoneFolderNotReturned,

    /// <summary>El teléfono no deja renombrar ({0}: el nombre nuevo).</summary>
    PhoneRenameRefused,

    /// <summary>El teléfono no aceptó los datos.</summary>
    PhoneDataRejected,

    /// <summary>El teléfono no respondió y se canceló la operación.</summary>
    PhoneNoResponse,

    /// <summary>En el camino hay un fichero donde se esperaba una carpeta ({0}).</summary>
    PhoneNotAFolder,

    /// <summary>No se pudo crear la carpeta en el teléfono ({0}: nombre; {1}: el error del sistema).</summary>
    PhoneCreateFailed,

    /// <summary>El teléfono dijo que creó la carpeta, pero no está ({0}).</summary>
    PhoneFolderNotCreated,

    /// <summary>No se pudo renombrar en el teléfono ({0}: nombre; {1}: el error del sistema).</summary>
    PhoneRenameFailed,

    /// <summary>
    /// El dispositivo está pero no dejó leer su marca de sesión (ocupado): no se sabe si es una sesión que
    /// vuelve, así que no se da de alta ahora; se reintenta ({0}: la raíz).
    /// </summary>
    MarkerUnreadable,

    /// <summary>
    /// El intento se cortó por dentro (una espera de E/S abandonada, el dispositivo que se fue y volvió)
    /// sin que nadie cancelara el fichero ni se cerrara el engine: cuenta como un intento y se reintenta.
    /// </summary>
    AttemptInterrupted,
}
