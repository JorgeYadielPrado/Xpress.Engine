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

/// <summary>Un cambio pedido que aún no está hecho: un celular ocupado tarda en atenderlo.</summary>
internal enum EntryEdit
{
    None,

    /// <summary>Una carpeta que se va a crear: aún no está.</summary>
    Creating,

    /// <summary>Va a cambiar de nombre (<see cref="Entry.NewName"/>).</summary>
    Renaming,

    /// <summary>Se va a borrar, ella o la carpeta en la que está.</summary>
    Deleting,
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
/// <param name="Items">En una carpeta que ya se conoce, cuántas cosas tiene.</param>
/// <param name="Size">En una carpeta de la que se conoce todo lo de dentro, lo que ocupa.</param>
/// <param name="IsSkipped">Es de las que se saltan (<see cref="DiskView.Skip"/>).</param>
internal sealed record Entry(string Path, bool IsFolder, long Length, DateTime? LastWriteUtc, bool IsHidden = false,
    EntryState State = EntryState.None, double Progress = 0, int Pending = 0, int Failed = 0, int? Items = null, long? Size = null, bool IsSkipped = false)
{
    public string Name => FilePath.Name(Path);

    /// <summary>Lo que se ha pedido hacerle y aún no está hecho.</summary>
    public EntryEdit Edit { get; init; }

    /// <summary>El nombre que tendrá.</summary>
    public string? NewName { get; init; }
}

/// <summary>Una carpeta, para enseñarla.</summary>
/// <param name="Folder">Su ruta completa.</param>
/// <param name="Entries">Lo que tiene: primero las carpetas.</param>
/// <param name="Space">El espacio del disco, si se sabe. De memoria, el de la última vez que se miró.</param>
/// <param name="SkippedCount">Las carpetas que hay y no se enseñan (<see cref="DiskView.HideSkipped"/>).</param>
/// <param name="FromMemory">Es lo que se sabía, sin mirar el disco.</param>
/// <param name="LooksDamaged">El disco parece dañado: en esta carpeta, o en otra de él, se vio algo que solo pasa así.</param>
internal sealed record Listing(string Folder, IReadOnlyList<Entry> Entries, Space? Space, int SkippedCount = 0, bool FromMemory = false, bool LooksDamaged = false);

/// <summary>El espacio de un disco, en bytes.</summary>
internal sealed record Space(long Free, long Total);

/// <summary>Lo encontrado, por ruta.</summary>
/// <param name="Truncated">Había más: se paró en el límite.</param>
/// <param name="Unread">Las carpetas en las que no se pudo mirar.</param>
internal sealed record Found(IReadOnlyList<Entry> Entries, bool Truncated, int Unread = 0);

/// <summary>Cómo se busca.</summary>
internal sealed record SearchOptions
{
    /// <summary>Cuántos como mucho. Por defecto 500; nunca más de 5.000.</summary>
    public int Limit { get; init; } = 500;

    /// <summary>También en lo oculto y lo del sistema. Por defecto no.</summary>
    public bool Hidden { get; init; }

    /// <summary>También en las carpetas que no se enseñan (<see cref="DiskView.HideSkipped"/>). Por defecto no.</summary>
    public bool Skipped { get; init; }
}

/// <summary>Lo que hay dentro de unas cosas, contado.</summary>
/// <param name="Folders">Las de dentro y las pedidas.</param>
/// <param name="Unread">Las carpetas en las que no se pudo mirar, o que en modo virtual no se conocen: con alguna, el tamaño es «al menos».</param>
internal sealed record Measured(int Files, int Folders, long Bytes, int Unread);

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

    /// <summary>También las carpetas que no se enseñan (<see cref="DiskView.HideSkipped"/>). Por defecto no.</summary>
    public bool Skipped { get; init; }

    /// <summary>Filtro rápido: unas palabras («playa 2024») o un patrón («*.mkv; *.avi | *muestra*», todo eso menos lo de detrás de la barra). Null, todo.</summary>
    public string? Filter { get; init; }
}
