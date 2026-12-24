using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Jobs;

/// <summary>Un trabajo de la cola. Su foto solo la cambia la cola, con su candado.</summary>
internal sealed class Job(ConvertJob now)
{
    public ConvertJob Now { get; set; } = now;

    /// <summary>Lo que está corriendo; null si no corre.</summary>
    public Running? Run { get; set; }

    public bool IsEnded => Now.State is JobState.Done or JobState.Failed or JobState.Cancelled;

    /// <param name="Ended">Acaba cuando ya no queda nada suyo: ni proceso ni fichero a medias.</param>
    internal sealed record Running(CancellationTokenSource Cancel, Brake Brake, TaskCompletionSource Ended);
}
