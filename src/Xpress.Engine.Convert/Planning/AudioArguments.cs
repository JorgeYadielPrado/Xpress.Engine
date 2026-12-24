using System.Globalization;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Cómo se le pide a FFmpeg el sonido.</summary>
internal static class AudioArguments
{
    /// <summary>MP2 y MP3 no admiten más.</summary>
    private const int _mostForMpeg = 48000;

    public static IEnumerable<string> Of(ConvertProfile profile, IReadOnlyList<AudioTrack> tracks)
    {
        var codec = FormatRules.AudioOf(profile);
        if (tracks.Count == 0)
        {
            return ["-an"];
        }

        if (codec == AudioCodec.Copy)
        {
            return ["-c:a", "copy", .. Marks(tracks)];
        }

        var wanted = profile.Audio ?? new();
        var rate = wanted.SampleRate ?? (codec is AudioCodec.Mp2 or AudioCodec.Mp3 && tracks.Any(one => one.SampleRate > _mostForMpeg) ? _mostForMpeg : (int?)null);
        // «loudnorm» sube a 192 kHz por su cuenta.
        if (wanted.Normalize)
        {
            rate ??= _mostForMpeg;
        }

        var filters = string.Join(',', Filters(wanted));
        return
        [
            "-c:a", Encoders.Of(codec), "-b:a", $"{wanted.Kbps}k",
            .. ChannelsOf(wanted, codec) is { } channels ? ["-ac", Number(channels)] : (string[])[],
            .. rate is { } hertz ? ["-ar", Number(hertz)] : (string[])[],
            .. filters.Length > 0 ? ["-af", filters] : (string[])[],
            .. Marks(tracks),
        ];
    }

    private static int? ChannelsOf(AudioProfile wanted, AudioCodec codec) =>
        codec is AudioCodec.Mp2 or AudioCodec.Mp3 ? Math.Min(2, wanted.Channels ?? 2) : wanted.Channels;

    private static IEnumerable<string> Filters(AudioProfile wanted)
    {
        // Rellena los huecos: sin esto, un corte en el sonido lo adelanta a la imagen hasta el final.
        yield return "aresample=async=1000";
        if (wanted.Normalize)
        {
            yield return "loudnorm=I=-16:TP=-1.5:LRA=11";
        }

        if (wanted.VolumeDb != 0)
        {
            yield return $"volume={wanted.VolumeDb}dB";
        }
    }

    /// <summary>La primera es la que suena al abrirlo.</summary>
    private static IEnumerable<string> Marks(IReadOnlyList<AudioTrack> tracks) =>
        tracks.SelectMany((_, at) => (string[])[$"-disposition:a:{at}", at == 0 ? "default" : "0"]);

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}
