namespace Xpress.Engine.Copy.Next;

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
}

/// <summary>Un fichero de la lista de trabajo de un destino.</summary>
/// <param name="Id">Su transferencia (para cancelarla, adelantarla o quitarla); 0 si ya está en el destino.</param>
/// <param name="Path">Su ruta dentro del destino.</param>
/// <param name="Length">Su tamaño.</param>
/// <param name="State">En qué está.</param>
/// <param name="First">Se pidió copiarlo primero.</param>
/// <param name="Code">Por qué falló, si falló (el texto lo da la interfaz por el código).</param>
internal sealed record WorkItem(TransferId Id, string Path, long Length, WorkState State, bool First = false, ReasonCode? Code = null);
