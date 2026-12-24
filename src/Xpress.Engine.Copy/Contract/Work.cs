namespace Xpress.Engine.Copy;

/// <summary>En qué está un fichero de la lista de trabajo de un destino.</summary>
internal enum WorkState
{
    /// <summary>Espera su turno.</summary>
    Queued,

    /// <summary>Se está copiando.</summary>
    Copying,

    /// <summary>Está en el destino: entregado en la sesión (o ya estaba).</summary>
    Done,

    /// <summary>No se pudo copiar.</summary>
    Failed,

    /// <summary>No cabe en el destino: espera en «No caben» a que haya sitio.</summary>
    NoRoom,
}

/// <summary>Lo que la lista de trabajo de un destino tiene en una de sus carpetas.</summary>
/// <param name="Files">Los que van justo ahí, uno por ruta (el último si se copia otra vez).</param>
/// <param name="Folders">Sus carpetas con algo por copiar o fallido dentro, a cualquier profundidad.</param>
internal sealed record FolderWork(IReadOnlyList<WorkItem> Files, IReadOnlyList<SubfolderWork> Folders);

/// <summary>Lo que falta dentro de una carpeta.</summary>
/// <param name="Pending">Ficheros que esperan o se copian.</param>
/// <param name="Failed">Ficheros que fallaron.</param>
internal sealed record SubfolderWork(string Name, int Pending, int Failed);

/// <summary>Un fichero que no cupo en un destino.</summary>
/// <param name="Id">Su fila en la lista de trabajo (para quitarlo).</param>
/// <param name="Path">Su ruta dentro del destino.</param>
/// <param name="Source">El fichero de origen.</param>
internal sealed record NoRoomItem(TransferId Id, string Path, string Source, long Length);

/// <summary>Un fichero de la lista de trabajo de un destino.</summary>
/// <param name="Id">Su transferencia (para cancelarla, adelantarla o quitarla); 0 si ya está en el destino.</param>
/// <param name="Path">Su ruta dentro del destino.</param>
/// <param name="Length">Su tamaño.</param>
/// <param name="State">En qué está.</param>
/// <param name="First">Se pidió copiarlo primero.</param>
/// <param name="Code">Por qué falló, si falló (el texto lo da la interfaz por el código).</param>
/// <param name="Detail">El mensaje del sistema, si lo hay: con «Other» es lo único que dice qué pasó.</param>
/// <param name="Source">El fichero de origen; null si ya estaba en el destino y no se sabe de cuál salió.</param>
internal sealed record WorkItem(
    TransferId Id, string Path, long Length, WorkState State, bool First = false, ReasonCode? Code = null, string? Detail = null, string? Source = null);
