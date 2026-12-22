namespace Xpress.Engine.Copy.Next.Features.Move;

/// <summary>Cómo va un origen hacia un destino.</summary>
internal enum LegState
{
    /// <summary>En cola, copiándose, en pausa, desconectado o fallido (se puede volver a copiar).</summary>
    Pending,

    /// <summary>Entregado, o ya estaba.</summary>
    Done,

    /// <summary>Otra copia iba ya hacia esa misma ruta: cuando acabe, se comprueba en el disco.</summary>
    Behind,

    /// <summary>No llegará por aquí (se canceló, no cupo, se omitió): el origen se queda.</summary>
    Lost,
}

/// <summary>Un destino de un origen que se mueve.</summary>
internal sealed class MoveLeg(TargetId target, string relative)
{
    public TargetId Target { get; } = target;
    public string Relative { get; } = relative;
    public LegState State { get; set; }
    public ReasonCode Why { get; set; }
}

/// <summary>Un origen que se mueve: cómo era al tirarlo, a dónde va y para qué tiradas.</summary>
internal sealed class MoveEntry(long id, string path, MoveOptions options)
{
    public long Id { get; } = id;
    public string Path { get; } = path;
    public MoveOptions Options { get; } = options;
    public required long Length { get; init; }
    public required DateTime LastWriteUtc { get; init; }
    public required string Volume { get; init; }
    public string? Drop { get; init; }

    /// <summary>Las tiradas que lo mueven (la primera da nombre a los avisos).</summary>
    public List<JobId> Jobs { get; } = [];
    public List<MoveLeg> Legs { get; } = [];

    /// <summary>Se conocen todos sus destinos: antes no se decide.</summary>
    public bool Settled { get; set; }

    /// <summary>Se está comprobando o quitando.</summary>
    public bool Busy { get; set; }
}

/// <summary>Una tirada que mueve.</summary>
internal sealed class MoveJob(MoveOptions options)
{
    public MoveOptions Options { get; } = options;
    /// <summary>
    /// Sigue una sesión guardada: solo se mueve lo que se movía, no todo lo que copia. Lo demás de esa tirada
    /// se copiaba y su origen no se toca.
    /// </summary>
    public bool Restored { get; init; }

    public HashSet<string> Sources { get; } = new(Paths.Comparer);
    public int Removed { get; set; }

    /// <summary>Orígenes suyos que se están comprobando o quitando.</summary>
    public int Busy { get; set; }

    /// <summary>Ya no le queda nada por copiar: termina cuando no quede nada quitándose.</summary>
    public bool RanOut { get; set; }
}
