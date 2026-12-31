namespace Xpress.Engine.Convert;

/// <summary>Por qué no se pudo. Su texto está en los recursos, con el mismo nombre.</summary>
internal enum ConvertProblem
{
    /// <summary>No están FFmpeg y ffprobe.</summary>
    ToolsMissing,
    SourceMissing,
    NotMedia,
    NoVideo,
    NoAudio,
    NoSubtitles,

    /// <summary>La pista pedida no está en el fichero.</summary>
    TrackMissing,

    /// <summary>Ese formato no puede llevar esos subtítulos.</summary>
    SubtitleNotInFormat,

    /// <summary>Ese formato no admite ese códec.</summary>
    CodecNotInFormat,
    WatermarkMissing,
    OutputExists,

    /// <summary>Se escribiría encima del original.</summary>
    OutputIsSource,

    /// <summary>Otro trabajo ya va a escribir ese fichero.</summary>
    OutputTaken,
    OutputNotWritable,
    NoRoom,

    /// <summary>Dejó de avanzar.</summary>
    Stalled,
    ToolFailed,

    /// <summary>Dura menos que el original: está cortado, o lo está el original. Se guarda con «ERROR» al final del nombre.</summary>
    Incomplete,

    /// <summary>Al resultado le falta la imagen o el sonido.</summary>
    TracksLost,
    Unexpected,
}
