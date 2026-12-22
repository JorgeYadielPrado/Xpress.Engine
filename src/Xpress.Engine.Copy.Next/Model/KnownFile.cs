namespace Xpress.Engine.Copy.Next;

/// <summary>Cómo está en un destino un fichero de la sesión.</summary>
internal enum KnownState
{
    /// <summary>Espera o se copia.</summary>
    Open,

    /// <summary>Entregado, o ya estaba.</summary>
    Delivered,

    /// <summary>En la lista, pero no va en camino: falló o no cabe.</summary>
    Outside,
}

/// <summary>Una cosa tirada en una tirada. Lo de otra es «aparte».</summary>
internal readonly record struct Throw(JobId Job, string Path);

/// <summary>Un fichero de la sesión en un destino.</summary>
internal sealed record KnownFile(string Relative, string Source, long Length, DateTime? LastWriteUtc, JobId Job, string? Drop, KnownState State, TransferId Id = default)
{
    /// <summary>Lo que había entregado en esa ruta antes de que este fuera hacia ella: si no llega, sigue siendo lo que hay.</summary>
    public KnownFile? Before { get; init; }

    /// <summary>Lo que hay en el destino en su ruta: él, o lo que había antes de que fuera hacia ella.</summary>
    public KnownFile? Here => State == KnownState.Delivered ? this : Before;

    /// <summary>Cambia cada vez que se entrega.</summary>
    public long Version { get; init; }

    /// <summary>Con qué se tiró: su tirada y, dentro de ella, la carpeta tirada (o él mismo, si iba suelto).</summary>
    public Throw Thrown => new(Job, Drop ?? Source);

    public bool IsSame(string relative, long length, DateTime lastWriteUtc, TimeSpan tolerance) =>
        LastWriteUtc is { } mine && new Stamp(Length, mine).IsSame(new Stamp(length, lastWriteUtc), tolerance)
        && string.Equals(TargetContents.NameOf(Relative), TargetContents.NameOf(relative), StringComparison.Ordinal);
}
