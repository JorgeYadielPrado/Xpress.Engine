namespace Xpress.Engine.Copy.Next.Features.Jobs;

/// <summary>Lo que se sabe de una tirada viva: cuánto falta y cómo acabó lo terminado.</summary>
internal sealed class JobState
{
    /// <summary>Ficheros planificados que aún no terminaron (en cola, en curso o por omitir).</summary>
    public int Open { get; set; }

    /// <summary>Ya se planificó todo lo tirado (hasta entonces no puede terminar).</summary>
    public bool Planned { get; set; }

    public int Completed { get; set; }
    public int Skipped { get; set; }
    public int Failed { get; set; }
    public int Cancelled { get; set; }

    public bool CanFinish => Planned && Open == 0;

    public JobResult Result => new(Completed, Skipped, Failed, Cancelled);
}
