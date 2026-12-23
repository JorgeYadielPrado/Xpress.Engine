namespace Xpress.Engine.Explorer;

/// <summary>Qué se busca al buscar repetidos.</summary>
internal sealed record DuplicateOptions
{
    /// <summary>Los más pequeños no se miran. Por defecto 1 byte: los vacíos son todos iguales y no dicen nada.</summary>
    public long MinLength { get; init; } = 1;

    /// <summary>También lo oculto y lo del sistema. Por defecto no.</summary>
    public bool Hidden { get; init; }
}

/// <summary>Ficheros con el mismo contenido, leído entero.</summary>
internal sealed record DuplicateGroup(long Length, IReadOnlyList<Entry> Files)
{
    /// <summary>Lo que se gana dejando uno.</summary>
    public long Spare => Length * (Files.Count - 1);
}

/// <summary>Los repetidos, primero los que más ocupan de más.</summary>
/// <param name="Unread">Los ficheros y carpetas que no se pudieron leer: puede haber más repetidos.</param>
internal sealed record Duplicates(IReadOnlyList<DuplicateGroup> Groups, IReadOnlyList<ChangeFailure> Unread);

/// <summary>Con qué se calcula una suma.</summary>
internal enum ChecksumKind
{
    Sha256,

    /// <summary>Viejas: valen para saber si algo se estropeó, no para fiarse de quién lo hizo.</summary>
    Md5,
    Sha1,
    Sha512,
}

/// <summary>La suma de un fichero.</summary>
/// <param name="Value">En hexadecimal y minúsculas. Null si no se pudo leer.</param>
/// <param name="Problem">Por qué no.</param>
internal sealed record Checksum(string Path, string? Value, string? Problem = null);

/// <summary>Un fichero comprobado con la suma que se guardó de él.</summary>
/// <param name="Problem">Por qué no se pudo leer: no está, no deja…</param>
internal sealed record CheckedFile(string Path, bool IsRight, string? Problem = null);
