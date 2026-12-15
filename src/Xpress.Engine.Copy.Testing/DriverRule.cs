namespace Xpress.Engine.Copy.Testing;

/// <summary>
/// Las reglas que un <see cref="ITargetDriver"/> cumple para que el motor copie con él sin perder ni
/// dañar nada. <see cref="TargetDriverContract.CheckAsync"/> devuelve las que no cumple.
/// </summary>
public enum DriverRule
{
    /// <summary>Un dispositivo recién preparado existe y responde (<see cref="ITargetDriver.RootExists"/>, <see cref="ITargetDriver.Responds"/>).</summary>
    Present,

    /// <summary><see cref="ITargetDriver.FreeSpace"/> no lanza y no es negativo.</summary>
    FreeSpace,

    /// <summary>
    /// La marca de sesión va y vuelve: sin marca se lee null; tras <see cref="ITargetDriver.WriteMarker"/>
    /// se lee la misma; tras <see cref="ITargetDriver.DeleteMarker"/>, null otra vez. Leerla nunca lanza.
    /// </summary>
    Marker,

    /// <summary><see cref="ITargetDriver.Stat"/> devuelve uno por ruta, en orden, y null para lo que no existe.</summary>
    Stat,

    /// <summary>Un parcial escrito a trozos y completado queda con su nombre final, su tamaño y (si sabe) su fecha.</summary>
    Complete,

    /// <summary>Mientras un parcial no se completa, el fichero no existe con su nombre final.</summary>
    NoFinalNameUntilComplete,

    /// <summary>Abortar un parcial no lanza ni deja el fichero con su nombre final; <see cref="ITargetDriver.DeletePart"/> nunca lanza.</summary>
    Abort,

    /// <summary>Completar sobre un fichero que ya existe lo reemplaza.</summary>
    Replace,

    /// <summary><see cref="ITargetDriver.CopyPartAsync"/> deja un parcial listo que al completarse es el fichero entero.</summary>
    CopyPart,

    /// <summary>Con <see cref="TargetDriverCapabilities.FileSystem"/>, lo escrito es idéntico byte a byte.</summary>
    Content,

    /// <summary>El motor copia con él una carpeta con ficheros pequeños y grandes, sin fallos ni parciales.</summary>
    EngineCopy,
}

/// <summary>Una regla incumplida.</summary>
/// <param name="Rule">La regla.</param>
/// <param name="Detail">El mensaje de la excepción que la rompió, o null si fue un resultado equivocado.</param>
public sealed record DriverContractFailure(DriverRule Rule, string? Detail = null);
