namespace Xpress.Engine.Index;

/// <summary>Qué es algo, por su extensión.</summary>
internal enum EntryKind : byte
{
    Other,
    Folder,
    Video,
    Audio,
    Image,
}

/// <summary>En qué orden sale lo encontrado.</summary>
internal enum FoundOrder
{
    /// <summary>Lo más parecido primero, y una carpeta antes que un fichero.</summary>
    Best,
    Name,
    Length,
    Modified,
}

/// <summary>Qué se busca.</summary>
/// <param name="Text">Unas palabras, en cualquier orden y sin importar tildes ni mayúsculas. Al menos una está en el nombre; las demás pueden estar en sus carpetas.
/// Con <c>*</c> (cualquier cosa) o <c>?</c> (una letra), la palabra es el nombre entero: <c>*.mp4</c> es lo que acaba así.</param>
internal sealed record IndexQuery(string Text)
{
    /// <summary>Solo esto.</summary>
    public EntryKind? Kind { get; init; }

    /// <summary>Solo en este sitio.</summary>
    public Guid? Place { get; init; }

    /// <summary>También lo que solo tiene las palabras en sus carpetas: de «Dark/Temporada 1/01.mkv», con «dark» sale el capítulo.</summary>
    public bool InPath { get; init; }

    public long? MinLength { get; init; }

    public long? MaxLength { get; init; }

    public FoundOrder Order { get; init; }

    public bool Descending { get; init; }

    /// <summary>Cuántos como mucho.</summary>
    public int Limit { get; init; } = 200;
}

/// <summary>Lo encontrado.</summary>
/// <param name="Total">Cuántos hay en total, contando las copias.</param>
internal sealed record Found(int Total, IReadOnlyList<FoundEntry> Entries);

/// <summary>Un nombre encontrado. El mismo fichero en dos discos es uno, con sus dos copias.</summary>
/// <param name="Length">De una carpeta, 0.</param>
/// <param name="Copies">Dónde está; primero, lo conectado.</param>
internal sealed record FoundEntry(string Name, EntryKind Kind, long Length, DateTimeOffset Modified, IReadOnlyList<FoundCopy> Copies);

/// <param name="IsConnected">Su disco está puesto: se puede abrir y copiar.</param>
internal sealed record FoundCopy(Guid Place, string Path, bool IsConnected);
