namespace Xpress.Engine.Convert.Planning;

/// <summary>Cuánto ocupará, antes de empezar.</summary>
internal static class SizeGuess
{
    /// <summary>Lo que gasta de más el fichero en sí.</summary>
    private const double _wrapping = 1.01;

    /// <summary>Bits por punto de H.264 con la calidad de serie, en una película normal de 1080.</summary>
    private const double _bitsPerPoint = 0.07;

    private const double _fullHd = 1920 * 1080;

    /// <returns>Null si no se sabe lo que dura.</returns>
    public static SizeEstimate? Of(MediaFile media, ConvertProfile profile, PickedTracks tracks)
    {
        if (media.Seconds is not { } seconds || profile.Format == OutputFormat.Srt)
        {
            return null;
        }

        var rule = FormatRules.Of(profile.Format);
        var isCopied = FormatRules.AudioOf(profile) == AudioCodec.Copy;
        double kbps = tracks.Audio.Sum(one => isCopied ? one.Kbps ?? 0 : (profile.Audio ?? new()).Kbps);
        var isExact = !isCopied || tracks.Audio.All(one => one.Kbps is not null);

        if (rule.Video.Length > 0 && media.Video is { } video)
        {
            var (image, isSure) = VideoKbps(video, profile.Video ?? new(), FormatRules.VideoOf(profile));
            (kbps, isExact) = (kbps + image, isExact && isSure);
        }

        return new SizeEstimate((long)(kbps * 1000 / 8 * seconds * _wrapping), isExact);
    }

    private static (double Kbps, bool IsSure) VideoKbps(VideoTrack video, VideoProfile profile, VideoCodec codec)
    {
        if (codec == VideoCodec.Copy)
        {
            return (video.Kbps ?? 0, video.Kbps is not null);
        }

        if (Rates.Kbps(video, profile, codec) is { } asked)
        {
            return (asked, true);
        }

        var size = FrameSize.Of(video, profile);
        double points = size.Width * size.Height;
        var frames = Rates.Frames(video, profile, codec) ?? (video.FrameRate > 0 ? video.FrameRate : 25);
        // Cada punto de una imagen pequeña cuesta más; y seis pasos de calidad son el doble.
        var perPoint = _bitsPerPoint * Math.Pow(points / _fullHd, -0.25) * Math.Pow(2, (VideoArguments.Crf(new VideoProfile().Quality) - VideoArguments.Crf(profile.Quality)) / 6);
        var guess = points * frames * perPoint * Rates.NeedOf(codec) / 1000;
        return (Math.Min(guess, Rates.Limit(video, profile, codec) ?? guess), false);
    }
}
