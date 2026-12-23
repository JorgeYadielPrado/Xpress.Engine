namespace Xpress.Engine.Explorer;

/// <summary>Cómo está un fichero para el motor de copia.</summary>
internal enum EntryState
{
    /// <summary>El motor no tiene que ver con él.</summary>
    None,

    /// <summary>Lo entregó en esta sesión.</summary>
    Delivered,

    /// <summary>Se está copiando.</summary>
    Copying,

    /// <summary>Espera su turno. Puede no estar aún en el disco.</summary>
    Queued,

    /// <summary>No se pudo copiar.</summary>
    Failed,

    /// <summary>Un parcial que quedó de una copia que ya no sigue.</summary>
    Partial,
}

/// <summary>Un fichero o una carpeta.</summary>
/// <param name="Path">Su ruta completa.</param>
/// <param name="Length">Lo que ocupa (0 en una carpeta).</param>
/// <param name="LastWriteUtc">Cuándo se cambió. Null si aún no está en el disco.</param>
/// <param name="IsHidden">Está oculto (solo sale si se piden).</param>
/// <param name="State">En un fichero, cómo está para el motor.</param>
/// <param name="Progress">De 0 a 1 mientras se copia.</param>
/// <param name="Pending">En una carpeta, los que faltan por copiar dentro.</param>
/// <param name="Failed">En una carpeta, los que fallaron dentro.</param>
internal sealed record Entry(string Path, bool IsFolder, long Length, DateTime? LastWriteUtc, bool IsHidden = false,
    EntryState State = EntryState.None, double Progress = 0, int Pending = 0, int Failed = 0)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>Una carpeta, para enseñarla.</summary>
/// <param name="Folder">Su ruta completa.</param>
/// <param name="Entries">Lo que tiene: primero las carpetas.</param>
/// <param name="Space">El espacio del disco, si se sabe.</param>
internal sealed record Listing(string Folder, IReadOnlyList<Entry> Entries, Space? Space);

/// <summary>El espacio de un disco, en bytes.</summary>
internal sealed record Space(long Free, long Total);

/// <summary>Lo encontrado, por ruta.</summary>
/// <param name="Truncated">Había más: se paró en el límite.</param>
internal sealed record Found(IReadOnlyList<Entry> Entries, bool Truncated);

/// <summary>Por qué se ordena una carpeta.</summary>
internal enum SortBy
{
    /// <summary>Por nombre, con los números por su valor: «Cap 2» antes que «Cap 10».</summary>
    Name,

    /// <summary>Por tamaño.</summary>
    Size,

    /// <summary>Por fecha.</summary>
    Date,

    /// <summary>Por extensión.</summary>
    Kind,
}

/// <summary>Cómo se mira una carpeta.</summary>
internal sealed record ViewOptions
{
    /// <summary>Las carpetas van siempre primero. Por defecto, por nombre.</summary>
    public SortBy Sort { get; init; } = SortBy.Name;

    /// <summary>Al revés. Por defecto no.</summary>
    public bool Descending { get; init; }

    /// <summary>También lo oculto y lo del sistema. Por defecto no.</summary>
    public bool Hidden { get; init; }

    /// <summary>Solo lo que tenga estas palabras en el nombre (filtro rápido). Null, todo.</summary>
    public string? Filter { get; init; }
}
