namespace Xpress.Engine.Convert;

/// <summary>Qué fichero sale. <see cref="Mp3"/> es solo el sonido y <see cref="Srt"/>, solo los subtítulos.</summary>
internal enum OutputFormat { Mp4, Mkv, Avi, Mpg, Ts, Mp3, Srt }

/// <summary>Qué admite un formato. Su extensión es su nombre.</summary>
/// <param name="Video">Sin ninguno, no lleva imagen.</param>
/// <param name="KeepsSubtitles">Puede llevarlos como pistas.</param>
internal sealed record FormatInfo(OutputFormat Format, IReadOnlyList<VideoCodec> Video, IReadOnlyList<AudioCodec> Audio, bool KeepsSubtitles);

/// <summary><see cref="Auto"/>: el de siempre de ese formato. <see cref="Copy"/>: el que trae, sin volver a comprimir.</summary>
internal enum VideoCodec { Auto, H264, Hevc, Mpeg4, Mpeg2, Mpeg1, Copy }

/// <summary><see cref="Auto"/>: el de siempre de ese formato. <see cref="Copy"/>: el que trae, sin volver a comprimir.</summary>
internal enum AudioCodec { Auto, Aac, Mp3, Mp2, Ac3, Copy }

/// <summary>Cómo entra la imagen en el tamaño pedido.</summary>
internal enum FrameFit
{
    /// <summary>Entera y sin deformar; una más pequeña se queda como está.</summary>
    Inside,

    /// <summary>Entera y sin deformar, con bandas negras hasta ese tamaño exacto.</summary>
    Bars,

    /// <summary>Estirada a ese tamaño exacto.</summary>
    Stretch,
}

/// <summary>Cuánto se esfuerza: a más, más tarda y menos ocupa lo mismo.</summary>
internal enum Effort { Fast, Balanced, Best }

/// <summary>Con qué se comprime. <see cref="Auto"/>: con la tarjeta, si la de este equipo sirve de verdad.</summary>
internal enum Acceleration { Off, Auto, Nvidia, Intel, Amd, Apple }

internal enum SubtitleMode
{
    None,

    /// <summary>Pegados en la imagen: se ven en cualquier reproductor y no se pueden quitar.</summary>
    Burn,

    /// <summary>Como pistas, para elegirlos al verlo.</summary>
    Keep,
}

internal enum WatermarkPlace { TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight }

internal enum WatermarkEffect { None, Fade, FromLeft, FromRight, FromTop, FromBottom, Bounce }
