namespace Xpress.Engine.Convert.Planning;

/// <summary>Cuántos fotogramas y qué tasa salen.</summary>
internal static class Rates
{
    /// <summary>Los únicos que existen en MPEG-1 y MPEG-2.</summary>
    private static readonly double[] _mpegRates = [24000 / 1001.0, 24, 25, 30000 / 1001.0, 30, 50, 60000 / 1001.0, 60];

    private const double _near = 0.01;

    /// <returns>Null: los que trae.</returns>
    public static double? Frames(VideoTrack video, VideoProfile profile, VideoCodec codec)
    {
        var wanted = profile.FrameRate is { } asked && !(profile.NeverRaise && video.FrameRate > 0 && asked >= video.FrameRate) ? asked : video.FrameRate;
        if (codec is VideoCodec.Mpeg1 or VideoCodec.Mpeg2 && !_mpegRates.Any(rate => Math.Abs(rate - wanted) < _near))
        {
            wanted = _mpegRates.FirstOrDefault(rate => rate >= wanted, _mpegRates[^1]);
        }

        return wanted <= 0 || Math.Abs(wanted - video.FrameRate) < _near ? null : wanted;
    }

    /// <summary>La tasa pedida; null, la que salga de la calidad.</summary>
    public static int? Kbps(VideoTrack video, VideoProfile profile, VideoCodec codec) =>
        profile.Kbps is { } asked ? Math.Min(asked, Limit(video, profile, codec) ?? asked) : null;

    /// <summary>Más que esto no aporta: es lo que trae, contado en lo que necesita el códec nuevo para verse igual. Null, no se sabe.</summary>
    public static int? Limit(VideoTrack video, VideoProfile profile, VideoCodec codec) =>
        profile.NeverRaise && video.Kbps is { } kbps ? (int)(kbps * Math.Max(1, NeedOf(codec) / NeedOf(video.Codec))) : null;

    /// <summary>Cuánto necesita cada códec para verse igual que H.264.</summary>
    public static double NeedOf(VideoCodec codec) => codec switch
    {
        VideoCodec.Hevc => 0.6,
        VideoCodec.Mpeg4 => 1.6,
        VideoCodec.Mpeg2 => 2.2,
        VideoCodec.Mpeg1 => 2.6,
        _ => 1,
    };

    private static double NeedOf(string codec) => codec switch
    {
        "hevc" or "vp9" => 0.6,
        "av1" => 0.5,
        "mpeg4" or "msmpeg4v3" or "wmv3" or "vc1" => 1.6,
        "mpeg2video" => 2.2,
        "mpeg1video" => 2.6,
        _ => 1,
    };
}
