using System.Text.RegularExpressions;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Lo que se sabe que va a fallar, antes de mirar el fichero.</summary>
internal static partial class ProfileCheck
{
    /// <returns>El nombre del dato que no vale; null si todos valen.</returns>
    public static string? BadField(ConvertProfile profile)
    {
        var (video, audio, mark, style) = (profile.Video ?? new(), profile.Audio ?? new(), profile.Watermark, profile.Subtitles?.Style);
        return
            video.Width is < 16 or > 16384 ? "video.width"
            : video.Height is < 16 or > 16384 ? "video.height"
            : video.Quality is < 1 or > 100 ? "video.quality"
            : video.Kbps is < 50 or > 500_000 ? "video.kbps"
            : video.FrameRate is < 1 or > 240 ? "video.frameRate"
            : video.Aspect is { } aspect && !AspectShape().IsMatch(aspect) ? "video.aspect"
            : audio.Kbps is < 16 or > 1536 ? "audio.kbps"
            : audio.Channels is < 1 or > 8 ? "audio.channels"
            : audio.SampleRate is < 8000 or > 192_000 ? "audio.sampleRate"
            : audio.VolumeDb is < -60 or > 60 ? "audio.volumeDb"
            : style is not null && !ColorShape().IsMatch(style.Color) ? "subtitles.style.color"
            : style is not null && !ColorShape().IsMatch(style.OutlineColor) ? "subtitles.style.outlineColor"
            : style is { Size: < 6 or > 100 } ? "subtitles.style.size"
            : style is { Outline: < 0 or > 10 } ? "subtitles.style.outline"
            : style is { Margin: < 0 or > 200 } ? "subtitles.style.margin"
            : style is { Shadow: < 0 or > 10 } ? "subtitles.style.shadow"
            : style?.Background is { } background && !ColorShape().IsMatch(background) ? "subtitles.style.background"
            : style is { BackgroundOpacity: < 1 or > 100 } ? "subtitles.style.backgroundOpacity"
            : mark is { WidthPercent: < 1 or > 100 } ? "watermark.widthPercent"
            : mark is { Opacity: < 1 or > 100 } ? "watermark.opacity"
            : mark is { Seconds: < 1 } ? "watermark.seconds"
            : mark is { EffectSeconds: < 0 or > 60 } ? "watermark.effectSeconds"
            : null;
    }

    [GeneratedRegex(@"^\d{1,2}:\d{1,2}$")]
    private static partial Regex AspectShape();

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex ColorShape();
}
