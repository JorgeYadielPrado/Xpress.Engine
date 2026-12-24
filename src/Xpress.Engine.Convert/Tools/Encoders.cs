namespace Xpress.Engine.Convert.Tools;

/// <summary>Cómo se llama en FFmpeg quien comprime cada códec.</summary>
internal static class Encoders
{
    public static string Of(VideoCodec codec, Acceleration acceleration) => Accelerated(acceleration, codec) ?? codec switch
    {
        VideoCodec.Copy => "copy",
        VideoCodec.Hevc => "libx265",
        VideoCodec.Mpeg4 => "mpeg4",
        VideoCodec.Mpeg2 => "mpeg2video",
        VideoCodec.Mpeg1 => "mpeg1video",
        _ => "libx264",
    };

    public static string Of(AudioCodec codec) => codec switch
    {
        AudioCodec.Copy => "copy",
        AudioCodec.Mp3 => "libmp3lame",
        AudioCodec.Mp2 => "mp2",
        AudioCodec.Ac3 => "ac3",
        _ => "aac",
    };

    /// <returns>Null si las tarjetas no comprimen ese códec.</returns>
    public static string? Accelerated(Acceleration acceleration, VideoCodec codec)
    {
        var name = codec switch { VideoCodec.H264 => "h264", VideoCodec.Hevc => "hevc", _ => null };
        var suffix = acceleration switch
        {
            Acceleration.Nvidia => "nvenc",
            Acceleration.Intel => "qsv",
            Acceleration.Amd => "amf",
            Acceleration.Apple => "videotoolbox",
            _ => null,
        };
        return name is null || suffix is null ? null : $"{name}_{suffix}";
    }
}
