namespace Xpress.Engine.Convert.Planning;

/// <summary>Qué admite cada formato y qué lleva de serie.</summary>
internal static class FormatRules
{
    /// <param name="Muxer">Cómo lo llama FFmpeg.</param>
    /// <param name="Video">Los que admite, el de serie primero. Vacío: no lleva imagen.</param>
    /// <param name="Audio">Los que admite, el de serie primero.</param>
    internal sealed record Rule(string Muxer, VideoCodec[] Video, AudioCodec[] Audio, bool KeepsSubtitles = false);

    private static readonly Dictionary<OutputFormat, Rule> _rules = new()
    {
        [OutputFormat.Mp4] = new("mp4", [VideoCodec.H264, VideoCodec.Hevc, VideoCodec.Mpeg4], [AudioCodec.Aac, AudioCodec.Mp3, AudioCodec.Ac3], KeepsSubtitles: true),
        [OutputFormat.Mkv] = new("matroska", [VideoCodec.H264, VideoCodec.Hevc, VideoCodec.Mpeg4, VideoCodec.Mpeg2, VideoCodec.Mpeg1],
            [AudioCodec.Aac, AudioCodec.Mp3, AudioCodec.Ac3, AudioCodec.Mp2], KeepsSubtitles: true),
        [OutputFormat.Avi] = new("avi", [VideoCodec.Mpeg4, VideoCodec.H264], [AudioCodec.Mp3, AudioCodec.Mp2, AudioCodec.Ac3]),
        [OutputFormat.Mpg] = new("mpeg", [VideoCodec.Mpeg2, VideoCodec.Mpeg1], [AudioCodec.Mp2, AudioCodec.Ac3]),
        [OutputFormat.Ts] = new("mpegts", [VideoCodec.H264, VideoCodec.Hevc, VideoCodec.Mpeg2], [AudioCodec.Aac, AudioCodec.Mp2, AudioCodec.Mp3, AudioCodec.Ac3]),
        [OutputFormat.Mp3] = new("mp3", [], [AudioCodec.Mp3]),
        [OutputFormat.Srt] = new("srt", [], []),
    };

    /// <summary>Los que salen y qué admite cada uno, para enseñarlos.</summary>
    public static IReadOnlyList<FormatInfo> All { get; } =
        [.. _rules.Select(one => new FormatInfo(one.Key, one.Value.Video, one.Value.Audio, one.Value.KeepsSubtitles)).OrderBy(one => one.Format)];

    public static Rule Of(OutputFormat format) => _rules[format];

    /// <summary>Si puede llevar esos subtítulos. Los que son dibujos, solo un MKV.</summary>
    public static bool Keeps(OutputFormat format, SubtitleTrack subtitle) =>
        subtitle.IsImage ? format == OutputFormat.Mkv : format == OutputFormat.Srt || Of(format).KeepsSubtitles;

    public static VideoCodec VideoOf(ConvertProfile profile) =>
        profile.Video?.Codec is { } codec and not VideoCodec.Auto ? codec : Of(profile.Format).Video.FirstOrDefault();

    public static AudioCodec AudioOf(ConvertProfile profile) =>
        profile.Audio?.Codec is { } codec and not AudioCodec.Auto ? codec : Of(profile.Format).Audio.FirstOrDefault();

    /// <summary>Lo que trae un fichero, sin comprimir otra vez, se admite siempre: si no cabe en el formato, lo dirá FFmpeg.</summary>
    public static bool Admits(ConvertProfile profile)
    {
        var rule = Of(profile.Format);
        return (rule.Video.Length == 0 || VideoOf(profile) is var video && (video == VideoCodec.Copy || rule.Video.Contains(video)))
            && (rule.Audio.Length == 0 || AudioOf(profile) is var audio && (audio == AudioCodec.Copy || rule.Audio.Contains(audio)));
    }
}
