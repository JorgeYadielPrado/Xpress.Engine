using System.Globalization;

namespace Xpress.Engine.Convert.Media;

/// <summary>De lo que dice ffprobe a lo que hay en el fichero.</summary>
internal static class MediaBuilder
{
    /// <summary>Más colores de los normales: el de los discos y servicios (PQ) y el de la televisión (HLG).</summary>
    private static readonly string[] _hdrTransfers = ["smpte2084", "arib-std-b67"];

    private static readonly string[] _imageSubtitles = ["hdmv_pgs_subtitle", "dvd_subtitle", "dvb_subtitle", "xsub"];

    public static MediaFile Build(string path, long length, Probe probe)
    {
        var streams = probe.Streams ?? [];
        var audio = streams.Where(one => one.Type == "audio").Select(ToAudio).ToList();
        // Una carátula también viene como vídeo.
        var video = streams.FirstOrDefault(one => one.Type == "video" && !one.Is("attached_pic") && one is { Width: > 0, Height: > 0 });
        var inside = streams.Where(one => one.Type == "subtitle").Select(ToSubtitle);
        return new MediaFile(
            path, length, Number(probe.Format?.Duration), video is null ? null : ToVideo(video, probe.Format, audio), audio, [.. inside, .. SubtitleFiles.Beside(path)],
            ToTags(probe.Format, video is null ? streams.FirstOrDefault(one => one.Type == "audio") : null));
    }

    /// <param name="song">En una canción, su sonido: algunos formatos (Ogg, Opus) lo escriben ahí. En un vídeo sería el nombre de la pista.</param>
    private static MediaTags? ToTags(Probe.FormatInfo? format, Probe.Stream? song)
    {
        // «3/12»: la tercera de doce.
        var track = int.TryParse(Tag("track")?.Split('/')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : (int?)null;
        var tags = new MediaTags(Tag("title"), Tag("artist") ?? Tag("album_artist"), Tag("album"), track);
        return tags == new MediaTags(null, null, null, null) ? null : tags;

        string? Tag(string name) => format?.Tag(name) ?? song?.Tag(name);
    }

    private static VideoTrack ToVideo(Probe.Stream stream, Probe.FormatInfo? format, List<AudioTrack> audio)
    {
        var (width, height) = (stream.Width!.Value, stream.Height!.Value);
        // Muchos solo dicen la tasa del fichero entero.
        var kbps = Kbps(stream) ?? (Number(format?.BitRate) is { } all and > 0 ? (int)(all / 1000) - audio.Sum(one => one.Kbps ?? 0) : null);
        return new VideoTrack(
            stream.Index, stream.Codec ?? "", width, height, (int)Math.Round(width * (Fraction(stream.PixelShape, ':') ?? 1)),
            Fraction(stream.FrameRate, '/') ?? 0, kbps > 0 ? kbps : null, _hdrTransfers.Contains(stream.Transfer));
    }

    private static AudioTrack ToAudio(Probe.Stream stream) => new(
        IdOf(stream), stream.Index, stream.Codec ?? "", stream.Tag("language"), stream.Tag("title"),
        stream.Channels ?? 0, (int)(Number(stream.SampleRate) ?? 0), Kbps(stream), stream.Is("default"));

    private static SubtitleTrack ToSubtitle(Probe.Stream stream) => new(
        IdOf(stream), stream.Index, null, stream.Codec ?? "", stream.Tag("language"), stream.Tag("title"),
        stream.Is("default"), stream.Is("forced"), _imageSubtitles.Contains(stream.Codec));

    private static string IdOf(Probe.Stream stream) => stream.Index.ToString(CultureInfo.InvariantCulture);

    private static int? Kbps(Probe.Stream stream) => Number(stream.BitRate ?? stream.Tag("BPS")) is { } bits and > 0 ? (int)(bits / 1000) : null;

    private static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    /// <summary>«24000/1001» o «16:11». «0:1» y «0/0» son que no lo sabe.</summary>
    private static double? Fraction(string? text, char divider) =>
        text?.Split(divider) is [var top, var bottom] && Number(top) is { } over and > 0 && Number(bottom) is { } under and > 0 ? over / under : null;
}
