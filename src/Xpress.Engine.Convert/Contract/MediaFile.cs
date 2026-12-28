namespace Xpress.Engine.Convert;

/// <summary>Qué hay dentro de un vídeo o un audio.</summary>
/// <param name="Length">Lo que ocupa.</param>
/// <param name="Seconds">Lo que dura; null si no lo dice.</param>
/// <param name="Video">Null si solo lleva sonido.</param>
/// <param name="Subtitles">Los de dentro y los que tiene al lado con su mismo nombre.</param>
/// <param name="Tags">Lo que lleva escrito de qué es; null si nada.</param>
internal sealed record MediaFile(
    string Path,
    long Length,
    double? Seconds,
    VideoTrack? Video,
    IReadOnlyList<AudioTrack> Audio,
    IReadOnlyList<SubtitleTrack> Subtitles,
    MediaTags? Tags = null);

/// <summary>Lo que lleva escrito dentro de qué es, tal como lo puso quien lo hizo. Cada dato, null si no está.</summary>
/// <param name="Track">Qué número tiene en su disco.</param>
internal sealed record MediaTags(string? Title, string? Artist, string? Album, int? Track);

/// <param name="Stream">Su número dentro del fichero.</param>
/// <param name="Width">Los puntos que tiene.</param>
/// <param name="DisplayWidth">Lo ancha que se ve: en un DVD los puntos no son cuadrados.</param>
/// <param name="Kbps">Su tasa; si no la dice, la del fichero sin el sonido.</param>
/// <param name="IsHdr">Con más colores de los que enseña una pantalla normal: sin corregirlos se ve gris.</param>
internal sealed record VideoTrack(int Stream, string Codec, int Width, int Height, int DisplayWidth, double FrameRate, int? Kbps, bool IsHdr);

/// <param name="Id">Para pedirla.</param>
/// <param name="Language">Como venga escrito; null si no lo dice.</param>
internal sealed record AudioTrack(string Id, int Stream, string Codec, string? Language, string? Title, int Channels, int SampleRate, int? Kbps, bool IsDefault);

/// <param name="Id">Para pedirlos.</param>
/// <param name="File">Su fichero, si no van dentro del vídeo.</param>
/// <param name="IsForced">Solo lo que no está en el idioma del sonido.</param>
/// <param name="IsImage">Son dibujos, no texto: se pueden pegar, pero no cambiarles la letra.</param>
internal sealed record SubtitleTrack(string Id, int Stream, string? File, string Codec, string? Language, string? Title, bool IsDefault, bool IsForced, bool IsImage);
