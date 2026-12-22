namespace Xpress.Engine.Copy.Next.Features.Jobs;

/// <summary>Lo que se sabe de una tirada viva: cuánto falta y cómo acabó lo terminado.</summary>
internal sealed class JobState
{
    /// <summary>Ficheros planificados que aún no terminaron (en cola, en curso o por omitir).</summary>
    public int Open { get; set; }

    /// <summary>Lo planificado hasta ahora, y de eso lo que ya acabó.</summary>
    public int Files { get; private set; }
    public long Bytes { get; private set; }
    public long BytesSettled { get; private set; }

    public void Admit(int files, long bytes) => (Open, Files, Bytes) = (Open + files, Files + files, Bytes + bytes);

    /// <summary>Un origen mide más o menos que al planificarlo.</summary>
    public void Resize(long more) => Bytes += more;

    public void Settle(long bytes) => (Open, BytesSettled) = (Open - 1, BytesSettled + bytes);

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

    public JobResult Result => new(Completed, Skipped, Failed, Cancelled, NoRoom, Bytes: Bytes);
}
