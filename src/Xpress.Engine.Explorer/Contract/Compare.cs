namespace Xpress.Engine.Explorer;

/// <summary>Cómo se comparan dos carpetas.</summary>
internal sealed record CompareOptions
{
    /// <summary>También las de dentro. Por defecto sí.</summary>
    public bool Deep { get; init; } = true;

    /// <summary>Lee los que ocupan lo mismo y los compara byte a byte: manda lo que tienen dentro, no la fecha. Tarda lo que tarde en leerse. Por defecto no.</summary>
    public bool Contents { get; init; }

    /// <summary>La fecha no cuenta: iguales si ocupan lo mismo. Para un disco que no la guarda. Por defecto no.</summary>
    public bool IgnoreDates { get; init; }

    /// <summary>Cuánto pueden separarse dos fechas y ser la misma. Por defecto 2 s: es lo que redondea FAT.</summary>
    public TimeSpan Tolerance { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>También lo oculto y lo del sistema. Por defecto no.</summary>
    public bool Hidden { get; init; }
}

/// <summary>En qué se distinguen los dos lados.</summary>
internal enum DifferenceKind
{
    Same,
    OnlyLeft,
    OnlyRight,
    LeftNewer,
    RightNewer,

    /// <summary>No son iguales, y la fecha no dice cuál es el bueno.</summary>
    Different,

    /// <summary>A un lado es un fichero y al otro una carpeta.</summary>
    Clash,

    /// <summary>No se pudo mirar en uno de los lados.</summary>
    Unread,
}

/// <summary>Algo que está en uno de los dos lados o en ambos. Una carpeta que solo está en uno sale una vez, sin lo de dentro.</summary>
/// <param name="Path">Desde la carpeta que se compara.</param>
internal sealed record Difference(string Path, DifferenceKind Kind, Entry? Left, Entry? Right);

/// <summary>Dos carpetas comparadas.</summary>
/// <param name="All">Todo, también lo igual, por ruta.</param>
internal sealed record Comparison(string Left, string Right, IReadOnlyList<Difference> All);

/// <summary>Hacia dónde se igualan dos carpetas.</summary>
internal enum SyncWay
{
    /// <summary>La derecha queda como la izquierda.</summary>
    ToRight,

    /// <summary>La izquierda queda como la derecha.</summary>
    ToLeft,

    /// <summary>A cada una le llega lo que le falta y lo más nuevo de la otra. No se borra nada.</summary>
    Both,
}

/// <summary>Qué se hace con una diferencia.</summary>
internal enum SyncAction
{
    /// <summary>Nada.</summary>
    Leave,
    CopyToRight,
    CopyToLeft,
    DeleteLeft,
    DeleteRight,
}

/// <summary>Lo que se va a hacer con una diferencia. La interfaz lo enseña y puede cambiarlo antes de empezar.</summary>
internal sealed record SyncStep(Difference Difference, SyncAction Action);
