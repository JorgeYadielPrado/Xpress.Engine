namespace Xpress.Engine.Convert;

/// <summary>Cómo va un trabajo, en un momento.</summary>
/// <param name="Progress">De 0 a 1.</param>
/// <param name="Speed">Cuántas veces más rápido que verlo.</param>
/// <param name="Length">Lo que ocupa el original.</param>
/// <param name="OutputLength">Lo que ocupa el resultado; null hasta que está.</param>
/// <param name="Acceleration">Con qué se comprimió; null mientras no se sabe.</param>
/// <param name="Problem">Por qué falló.</param>
/// <param name="Detail">Lo que dijo FFmpeg, si dijo algo.</param>
internal sealed record ConvertJob(
    Guid Id,
    ConvertRequest Request,
    JobState State,
    double Progress,
    double? Speed,
    double? SecondsLeft,
    long? Length,
    double? Seconds,
    SizeEstimate? Estimate,
    long? OutputLength,
    Acceleration? Acceleration,
    ConvertProblem? Problem,
    string? Detail,
    DateTimeOffset AddedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt);

internal enum JobState
{
    Waiting,
    Converting,

    /// <summary>Ya está escrito y se mira que esté entero.</summary>
    Checking,
    Paused,
    Done,
    Failed,
    Cancelled,
}

/// <summary>Un trabajo que se pidió: el suyo, o por qué no se admite.</summary>
internal sealed record AddedJob(string Source, Guid? Id, ConvertProblem? Problem = null);
