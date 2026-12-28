namespace Xpress.Engine.Explorer;

/// <summary>Cómo se borra.</summary>
internal sealed record DeleteOptions
{
    /// <summary>
    /// A la papelera del sistema en vez de borrarlo del todo. Un disco puede no tener: entonces falla y lo dice, nunca lo borra a cambio.
    /// Por defecto no.
    /// </summary>
    public bool ToTrash { get; init; }

    /// <summary>
    /// Quita también las carpetas que se queden vacías por encima de lo borrado, hasta esta (sin ella). Vacía es sin nada que se vea: lo
    /// oculto que deja el sistema se va con ella. Null, no quita ninguna: es lo que hace un explorador.
    /// </summary>
    public string? CleanUpTo { get; init; }
}

/// <summary>Qué hace una operación.</summary>
internal enum OperationKind
{
    /// <summary>Borrar del todo.</summary>
    Delete,

    /// <summary>Mandar a la papelera.</summary>
    Recycle,

    /// <summary>Copiar.</summary>
    Copy,

    /// <summary>Mover.</summary>
    Move,

    /// <summary>Copiar sin que sea trabajo del destino (<see cref="PasteOptions.Apart"/>).</summary>
    Apart,

    /// <summary>Cambiar muchos nombres.</summary>
    Rename,

    /// <summary>Igualar dos carpetas: copiar y borrar.</summary>
    Sync,

    /// <summary>Quitar de los destinos lo que dejó una tirada.</summary>
    Remove,

    /// <summary>Leer carpetas por adelantado (<see cref="FileExplorer.Learn"/>). No cambia nada.</summary>
    Learn,
}

/// <summary>Por dónde va una operación.</summary>
internal enum OperationState
{
    /// <summary>Espera a que el disco acabe lo que tiene delante.</summary>
    Waiting,
    Running,
    Done,
}

/// <summary>Cómo va una operación.</summary>
/// <param name="Files">Los ya vistos, también los que no se pudo. Lo que va entero a la papelera o cambia de carpeta cuenta por uno. Al copiar, uno por cada sitio.</param>
/// <param name="Total">Los que son. Crece mientras se cuenta lo que hay dentro de las carpetas.</param>
/// <param name="Bytes">Lo que ocupan los hechos y lo escrito del que va a medias.</param>
/// <param name="TotalBytes">Lo que ocupan todos.</param>
internal sealed record OperationProgress(int Files, int Total, long Bytes, long TotalBytes);

/// <summary>Cómo acabó una operación.</summary>
/// <param name="Files">Los hechos.</param>
/// <param name="Failed">Lo que no se pudo y por qué. Lo demás se hizo igual.</param>
/// <param name="Cancelled">Se paró antes de acabar: lo hecho, hecho está.</param>
internal sealed record OperationResult(int Files, long Bytes, IReadOnlyList<ChangeFailure> Failed, bool Cancelled);

/// <summary>Algo que no se pudo cambiar.</summary>
internal sealed record ChangeFailure(string Path, string Reason);
