namespace Xpress.Engine.Convert;

/// <summary>Cómo se quiere el resultado. Sin decir nada: MP4 con H.264 y AAC, que se ve en cualquier sitio, sin agrandar nada.</summary>
/// <param name="Video">Null: lo de serie.</param>
/// <param name="Audio">Null: lo de serie.</param>
/// <param name="Subtitles">Null: ninguno.</param>
/// <param name="Watermark">Null: ninguna.</param>
internal sealed record ConvertProfile(
    OutputFormat Format = OutputFormat.Mp4,
    VideoProfile? Video = null,
    AudioProfile? Audio = null,
    SubtitleProfile? Subtitles = null,
    Watermark? Watermark = null);

/// <summary>Cómo se quiere la imagen.</summary>
/// <param name="Width">Lo más ancha que puede quedar; null, como venga.</param>
/// <param name="Height">Lo más alta que puede quedar; null, como venga.</param>
/// <param name="Quality">De 1 a 100, igual para todos los códecs. No cuenta si se pide <paramref name="Kbps"/>.</param>
/// <param name="Kbps">Su tasa; null, la que pida la calidad.</param>
/// <param name="FrameRate">Null, los suyos.</param>
/// <param name="Aspect">La forma con la que se enseña («16:9»), para reproductores que la necesitan escrita; null, la suya.</param>
/// <param name="NeverRaise">No pedir más tasa ni más fotogramas de los que trae: solo daría un fichero más grande.</param>
internal sealed record VideoProfile(
    VideoCodec Codec = VideoCodec.Auto,
    int? Width = null,
    int? Height = null,
    FrameFit Fit = FrameFit.Inside,
    int Quality = 70,
    int? Kbps = null,
    double? FrameRate = null,
    string? Aspect = null,
    bool NeverRaise = true,
    Effort Effort = Effort.Balanced,
    Acceleration Acceleration = Acceleration.Auto);

/// <summary>Cómo se quiere el sonido.</summary>
/// <param name="Channels">Null, los suyos.</param>
/// <param name="SampleRate">Null, la suya.</param>
/// <param name="VolumeDb">Cuánto se sube o se baja.</param>
/// <param name="Normalize">Dejarlo todo al mismo volumen.</param>
/// <param name="KeepAll">Todas las pistas, y no solo una.</param>
/// <param name="Languages">Los idiomas que se prefieren, el mejor primero («es», «en»).</param>
internal sealed record AudioProfile(
    AudioCodec Codec = AudioCodec.Auto,
    int Kbps = 160,
    int? Channels = 2,
    int? SampleRate = null,
    int VolumeDb = 0,
    bool Normalize = false,
    bool KeepAll = false,
    IReadOnlyList<string>? Languages = null);

/// <param name="Languages">Los idiomas que se prefieren, el mejor primero. Con el sonido ya en uno de ellos, solo van los forzados.</param>
/// <param name="Style">La letra de los que se pegan; null, la de serie.</param>
internal sealed record SubtitleProfile(SubtitleMode Mode = SubtitleMode.None, IReadOnlyList<string>? Languages = null, SubtitleStyle? Style = null);

/// <summary>La letra de los subtítulos pegados. Los tamaños son para una imagen de 288 de alto y crecen con ella.</summary>
/// <param name="Font">Null, la del sistema.</param>
/// <param name="Color">«#RRGGBB».</param>
/// <param name="Margin">Desde abajo.</param>
/// <param name="Shadow">Cuánto se separa la sombra; 0, sin ella. Con fondo no se ve: la tapa.</param>
/// <param name="Background">«#RRGGBB» de una caja detrás de la letra; null, sin caja.</param>
/// <param name="BackgroundOpacity">Cuánto tapa la caja: de 1 a 100.</param>
internal sealed record SubtitleStyle(
    string? Font = null,
    int Size = 20,
    bool IsBold = false,
    string Color = "#FFFFFF",
    string OutlineColor = "#000000",
    int Outline = 2,
    int Margin = 18,
    int Shadow = 0,
    string? Background = null,
    int BackgroundOpacity = 100);

/// <summary>Una imagen encima del vídeo.</summary>
/// <param name="Image">Su ruta completa.</param>
/// <param name="WidthPercent">Cuánto ocupa a lo ancho.</param>
/// <param name="Seconds">Cuánto se ve desde el principio; null, siempre.</param>
/// <param name="EffectSeconds">Cuánto tarda en entrar y en salir.</param>
internal sealed record Watermark(
    string Image,
    WatermarkPlace Place = WatermarkPlace.BottomRight,
    int Margin = 20,
    int WidthPercent = 12,
    int Opacity = 100,
    int? Seconds = null,
    WatermarkEffect Effect = WatermarkEffect.None,
    double EffectSeconds = 1);
