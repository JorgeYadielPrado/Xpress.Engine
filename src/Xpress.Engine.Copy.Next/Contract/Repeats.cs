namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Qué se hace con un fichero que ya está en el destino, en la sesión, en otra ruta. El mismo fichero es el que
/// coincide en nombre, tamaño y fecha (<see cref="CopyOptions.IdenticalTolerance"/>), venga de donde venga.
/// </summary>
internal enum RepeatedFiles
{
    /// <summary>
    /// Se omite si llegó por algo tirado aparte: gana lo primero que se tiró. Dentro de una misma carpeta tirada
    /// se copian todas sus rutas, para que llegue entera. Por defecto.
    /// </summary>
    SkipAcrossDrops,

    /// <summary>Se copia en cada ruta en la que caiga.</summary>
    CopyEveryPath,

    /// <summary>Una sola vez por destino, también dentro de una misma carpeta.</summary>
    SkipAlways,
}

/// <summary>
/// Qué se hace cuando otro fichero (no coincide en tamaño o fecha) cae en una ruta que ya ocupa uno de la
/// sesión. Dentro de una misma tirada queda siempre el primero en orden natural.
/// </summary>
internal enum PathConflicts
{
    /// <summary>Queda el último que se tira: si el anterior esperaba o se copiaba, sale de la lista. Por defecto.</summary>
    Replace,

    /// <summary>Queda el que ya estaba; el nuevo se omite.</summary>
    KeepFirst,
}
