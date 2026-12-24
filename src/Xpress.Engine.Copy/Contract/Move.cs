namespace Xpress.Engine.Copy;

/// <summary>Qué se hace con el origen de un fichero movido cuando ya está en todos sus destinos.</summary>
internal enum SourceRemoval
{
    /// <summary>Se borra del todo. Por defecto.</summary>
    Delete,

    /// <summary>Va a la papelera del sistema: necesita <see cref="EngineServices.RecycleBin"/>.</summary>
    Recycle,
}

/// <summary>
/// Mover en vez de copiar (<see cref="CopyOptions.Move"/>). El origen de cada fichero se quita solo cuando
/// <b>todos</b> sus destinos lo tienen completo, comprobado y asegurado en el disco, y ninguna otra copia
/// lo va a leer; ante la duda, se queda (<see cref="SourceKept"/>). Un destino en pausa, desconectado o con
/// el fichero fallido hace esperar al origen; uno que se cancela entero deja de contar.
/// </summary>
internal sealed record MoveOptions
{
    public SourceRemoval Removal { get; init; } = SourceRemoval.Delete;

    /// <summary>
    /// Quita también las carpetas del origen que quedan vacías, hasta la carpeta tirada incluida y nunca
    /// más arriba. Por defecto, sí.
    /// </summary>
    public bool RemoveEmptyFolders { get; init; } = true;
}

/// <summary>La papelera del sistema. Es código de cada sistema: el motor no trae ninguna, la enchufa el cliente.</summary>
internal interface IRecycleBin
{
    /// <summary>Manda a la papelera un fichero o una carpeta vacía. Lanza si no puede (no borra a cambio).</summary>
    public void Recycle(string path);
}
