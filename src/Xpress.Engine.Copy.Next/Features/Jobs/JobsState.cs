namespace Xpress.Engine.Copy.Next.Features.Jobs;

/// <summary>Lo que se sabe de una tirada viva: cuánto falta y cómo acabó lo terminado.</summary>
internal sealed class JobState
{
    /// <summary>Ficheros planificados que aún no terminaron (en cola, en curso o por omitir).</summary>
    public int Open { get; set; }

    /// <summary>Los destinos y opciones de la tirada (lo añadido va igual).</summary>
    public required IReadOnlyList<TargetId> Targets { get; init; }
    public required CopyOptions Options { get; init; }

    /// <summary>Recorridos pedidos y aún sin planificar (hasta 0 no puede terminar).</summary>
    public int Planning { get; set; }

    public int Completed { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int Cancelled { get; set; }
    public int NoRoom { get; set; }

    public bool CanFinish => Planning == 0 && Open == 0;

    public JobResult Result => new(Completed, Skipped, Failed, Cancelled, NoRoom);
}
