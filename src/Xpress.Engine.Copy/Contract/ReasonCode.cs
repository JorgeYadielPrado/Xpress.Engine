namespace Xpress.Engine.Copy;

/// <summary>
/// Por qué un fichero se omitió, falló o espera. Es el código fijo que la interfaz usa para decidir;
/// el texto, en el idioma del motor, sale de los recursos (<c>Reason_&lt;código&gt;</c>).
/// </summary>
internal enum ReasonCode
{
    /// <summary>Sin código más concreto: el texto lleva el detalle.</summary>
    Other,

    /// <summary>Fichero vacío (0 bytes) y el motor no copia vacíos.</summary>
    EmptyFile,

    /// <summary>Origen y destino son el mismo fichero.</summary>
    SameFile,

    /// <summary>El origen y el destino son el mismo celular, que solo hace una cosa a la vez.</summary>
    SameDevice,

    /// <summary>El celular del que se copia ya no está. No se le espera, como a un disco: quien lo trajo se lo pudo llevar.</summary>
    SourceDisconnected,

    /// <summary>Ya hay una copia hacia esa ruta del destino.</summary>
    AlreadyQueued,

    /// <summary>Ya está igual en el destino.</summary>
    AlreadyThere,

    /// <summary>Lo tirado no existe.</summary>
    SourceMissing,

    /// <summary>El origen cambió mientras se copiaba.</summary>
    SourceChanged,

    /// <summary>Lo escrito no es el fichero entero y en orden (faltó o sobró algún trozo): la copia se descarta.</summary>
    IncompleteWrite,

    /// <summary>No hay espacio en el destino. Definitivo: no se reintenta.</summary>
    DiskFull,

    /// <summary>El fichero es demasiado grande para el sistema de ficheros del destino. Definitivo.</summary>
    FileTooLarge,

    /// <summary>El nombre no vale en el destino. Definitivo.</summary>
    InvalidName,

    /// <summary>La ruta es demasiado larga para el destino. Definitivo.</summary>
    PathTooLong,

    /// <summary>No cabe en el espacio libre del destino: queda en su lista «No caben». No es un fallo.</summary>
    NoRoom,

    /// <summary>El origen no responde (una carpeta de red caída): el fichero espera a que vuelva, sin gastar intentos.</summary>
    SourceUnavailable,

    /// <summary>Una operación de disco no respondió en su plazo (<see cref="EngineOptions.StallTimeout"/>): se reintenta.</summary>
    Stalled,

    /// <summary>La raíz del destino ya no está: el dispositivo no está conectado.</summary>
    TargetDisconnected,

    /// <summary>El mismo fichero ya está en el destino en otra ruta (<see cref="RepeatedFiles"/>).</summary>
    AlreadyOnTarget,

    /// <summary>Otro fichero de la sesión ya está en esa ruta (<see cref="PathConflicts"/>).</summary>
    PathTaken,

    /// <summary>Otro fichero tirado después ocupa su ruta (<see cref="PathConflicts.Replace"/>).</summary>
    Replaced,

    /// <summary>El alcance sería la raíz del destino: borraría lo que no es de la copia. No se toca.</summary>
    RootScope,

    /// <summary>El origen no se pudo ver entero: lo que falta parecería que sobra. No se borra nada.</summary>
    SourceIncomplete,

    /// <summary>Algo que sobraba no se pudo borrar.</summary>
    DeleteFailed,

    /// <summary>Algo no se pudo mover dentro del destino.</summary>
    MoveFailed,

    /// <summary>El destino no se puede recorrer: no se sabe qué sobra.</summary>
    TargetUnreadable,

    /// <summary>Ya estaba en otro sitio del destino y se movió al suyo.</summary>
    MovedInPlace,

    /// <summary>El origen ya no está: esta sesión lo movió.</summary>
    SourceMoved,

    /// <summary>Mover: no todos los destinos lo tienen completo y asegurado. El origen se queda.</summary>
    MoveIncomplete,

    /// <summary>Mover: se canceló en algún destino. El origen se queda.</summary>
    MoveCancelled,

    /// <summary>Mover: el origen cambió después de tirarlo. Se queda.</summary>
    SourceChangedBeforeRemoval,

    /// <summary>Mover: no se pudo quitar el origen.</summary>
    RemoveFailed,

    /// <summary>Mover: se cambió de disco de origen, y no todas sus copias salieron de este. Se queda.</summary>
    SourceSwitched,

    /// <summary>Un disco que ayuda no lo pudo leer: lo lee el original, sin gastar un intento.</summary>
    HelperMismatch,

    /// <summary>Su destino no contesta: ya se colgó en varios ficheros seguidos, y este no se intentó.</summary>
    TargetHung,

    /// <summary>El dispositivo está ocupado con otra cosa: el fichero espera su turno, sin gastar intentos.</summary>
    DeviceBusy,

    /// <summary>El dispositivo no dejó leer su marca de sesión (ocupado): no se sabe si es uno que vuelve. Se vuelve a intentar.</summary>
    MarkerUnreadable,

    /// <summary>El dispositivo no admite escribir sin caché (<see cref="WriteMode.Unbuffered"/>): el cliente decide si lo pasa a con caché.</summary>
    UnbufferedNotSupported,

    /// <summary>El motor se cerró antes de terminar.</summary>
    EngineClosed,

    /// <summary>En el historial: lo borró otro programa.</summary>
    DeletedOutside,

    /// <summary>En el historial: lo copió otro programa.</summary>
    CopiedOutside,
}
