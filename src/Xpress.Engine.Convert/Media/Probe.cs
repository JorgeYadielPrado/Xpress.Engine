using System.Text.Json.Serialization;

namespace Xpress.Engine.Convert.Media;

/// <summary>Lo que contesta ffprobe, solo con lo que hace falta. Los números los escribe como texto.</summary>
internal sealed record Probe(IReadOnlyList<Probe.Stream>? Streams, Probe.FormatInfo? Format)
{
    internal sealed record FormatInfo(string? Duration, [property: JsonPropertyName("bit_rate")] string? BitRate, IReadOnlyDictionary<string, string>? Tags = null)
    {
        public string? Tag(string name) => Find(Tags, name);
    }

    /// <summary>Las etiquetas se escriben en mayúsculas o en minúsculas según quién hizo el fichero.</summary>
    private static string? Find(IReadOnlyDictionary<string, string>? tags, string name) =>
        tags?.FirstOrDefault(tag => tag.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value?.Trim() is { Length: > 0 } value ? value : null;

    internal sealed record Stream(
        int Index,
        [property: JsonPropertyName("codec_type")] string? Type,
        [property: JsonPropertyName("codec_name")] string? Codec,
        int? Width,
        int? Height,
        [property: JsonPropertyName("sample_aspect_ratio")] string? PixelShape,
        [property: JsonPropertyName("avg_frame_rate")] string? FrameRate,
        [property: JsonPropertyName("color_transfer")] string? Transfer,
        [property: JsonPropertyName("bit_rate")] string? BitRate,
        int? Channels,
        [property: JsonPropertyName("sample_rate")] string? SampleRate,
        IReadOnlyDictionary<string, string>? Tags,
        IReadOnlyDictionary<string, int>? Disposition)
    {
        public string? Tag(string name) => Find(Tags, name);

        public bool Is(string disposition) => Disposition?.GetValueOrDefault(disposition) == 1;
    }
}
