using System.Globalization;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Cómo se le pide a cada compresor la calidad, la tasa y el esfuerzo: cada uno lo llama a su manera.</summary>
internal static class VideoArguments
{
    public static IEnumerable<string> Of(VideoTrack video, ConvertProfile profile, Acceleration acceleration)
    {
        var codec = FormatRules.VideoOf(profile);
        if (codec == VideoCodec.Copy)
        {
            return ["-c:v", "copy"];
        }

        var wanted = profile.Video ?? new();
        return
        [
            "-c:v", Encoders.Of(codec, acceleration),
            .. EffortOf(wanted.Effort, codec, acceleration),
            .. Rates.Kbps(video, wanted, codec) is { } kbps
                ? Fixed(kbps, codec)
                : [.. ByQuality(wanted.Quality, codec, acceleration), .. Capped(Rates.Limit(video, wanted, codec), codec, acceleration)],
            .. KeyFrames(codec),
            .. Compatible(codec, profile.Format),
        ];
    }

    /// <summary>La calidad de 1 a 100 en la escala de x264: 70 es 22,5, donde ya no se nota la diferencia.</summary>
    public static double Crf(int quality) => 40 - Math.Clamp(quality, 1, 100) * 0.25;

    private static IEnumerable<string> EffortOf(Effort effort, VideoCodec codec, Acceleration acceleration) => (codec, acceleration) switch
    {
        (_, Acceleration.Nvidia) => ["-preset", Pick(effort, "p2", "p4", "p6")],
        (_, Acceleration.Intel) => ["-preset", Pick(effort, "veryfast", "medium", "slow")],
        (_, Acceleration.Amd) => ["-quality", Pick(effort, "speed", "balanced", "quality")],
        (_, Acceleration.Apple) => [],
        (VideoCodec.H264 or VideoCodec.Hevc, _) => ["-preset", Pick(effort, "veryfast", "medium", "slow")],
        // Medido: «trellis» se nota y casi no tarda más; lo demás tarda mucho más y apenas gana.
        (VideoCodec.Mpeg4, _) when effort == Effort.Balanced => ["-trellis", "2"],
        (VideoCodec.Mpeg4, _) when effort == Effort.Best => ["-trellis", "2", "-cmp", "2", "-subcmp", "2", "-mbd", "rd"],
        _ => effort == Effort.Best ? ["-trellis", "2", "-cmp", "2", "-subcmp", "2"] : [],
    };

    private static IEnumerable<string> ByQuality(int quality, VideoCodec codec, Acceleration acceleration) => (codec, acceleration) switch
    {
        (_, Acceleration.Nvidia) => ["-rc", "vbr", "-cq", Number(Crf(quality)), "-b:v", "0"],
        (_, Acceleration.Intel) => ["-global_quality", Number(Math.Round(Crf(quality)))],
        (_, Acceleration.Amd) => ["-rc", "cqp", "-qp_i", Number(Math.Round(Crf(quality))), "-qp_p", Number(Math.Round(Crf(quality)))],
        (_, Acceleration.Apple) => ["-q:v", Number(Math.Clamp(quality - 10, 1, 100))],
        // x265 da lo mismo con unos cuatro pasos más.
        (VideoCodec.Hevc, _) => ["-crf", Number(Crf(quality) + 4)],
        (VideoCodec.H264, _) => ["-crf", Number(Crf(quality))],
        _ => ["-q:v", Number(Math.Round(2 + (100 - Math.Clamp(quality, 1, 100)) * 0.12))],
    };

    /// <summary>Por calidad, sin pasar nunca de lo que traía. Los que no saben respetar las dos cosas, solo la calidad.</summary>
    private static IEnumerable<string> Capped(int? limit, VideoCodec codec, Acceleration acceleration) =>
        limit is { } most && codec is VideoCodec.H264 or VideoCodec.Hevc && acceleration is Acceleration.Off or Acceleration.Nvidia
            ? ["-maxrate", $"{most}k", "-bufsize", $"{most * 2}k"]
            : [];

    private static IEnumerable<string> Fixed(int kbps, VideoCodec codec) => codec is VideoCodec.Mpeg1 or VideoCodec.Mpeg2
        // Un reproductor de DVD lee a un ritmo fijo.
        ? ["-b:v", $"{kbps}k", "-minrate", $"{kbps}k", "-maxrate", $"{kbps}k", "-bufsize", $"{kbps * 2}k"]
        : ["-b:v", $"{kbps}k", "-maxrate", $"{kbps * 3 / 2}k", "-bufsize", $"{kbps * 2}k"];

    /// <summary>Lo que piden los televisores y los reproductores de mesa para abrirlo.</summary>
    private static IEnumerable<string> Compatible(VideoCodec codec, OutputFormat format) => codec switch
    {
        VideoCodec.Mpeg4 when format == OutputFormat.Avi => ["-bf", "0", "-vtag", "XVID"],
        VideoCodec.Hevc when format == OutputFormat.Mp4 => ["-tag:v", "hvc1"],
        _ => [],
    };

    /// <summary>Cada cuánto va una imagen entera. De serie son 12, y en eso se irían los kilobits que le faltan al resto.</summary>
    private static string[] KeyFrames(VideoCodec codec) => codec switch
    {
        VideoCodec.Mpeg4 => ["-g", "250"],
        // Un reproductor de discos no admite más.
        VideoCodec.Mpeg1 or VideoCodec.Mpeg2 => ["-g", "15"],
        _ => [],
    };

    private static string Pick(Effort effort, string fast, string balanced, string best) => effort switch
    {
        Effort.Fast => fast,
        Effort.Best => best,
        _ => balanced,
    };

    private static string Number(double number) => number.ToString(CultureInfo.InvariantCulture);
}
