using System.Text;

namespace Xpress.Engine.Convert.Media;

/// <summary>Los subtítulos sueltos junto a un vídeo: «Peli.srt», «Peli.es.srt», «Peli.es.forced.srt».</summary>
internal static class SubtitleFiles
{
    private static readonly string[] _extensions = [".srt", ".ass", ".ssa", ".vtt"];

    /// <summary>Lo que Windows escribía antes de UTF-8, y así están muchos en español.</summary>
    private static readonly Encoding _old = Encoding.Latin1;

    public static IEnumerable<SubtitleTrack> Beside(string video)
    {
        var name = Path.GetFileNameWithoutExtension(video);
        return FilesIn(Path.GetDirectoryName(video)!)
            .Where(file => _extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .Where(file => Path.GetFileNameWithoutExtension(file) is var own
                && own.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (own.Length == name.Length || own[name.Length] == '.'))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Select(file => ToTrack(file, Path.GetFileNameWithoutExtension(file)[name.Length..].Split('.', StringSplitOptions.RemoveEmptyEntries)));
    }

    /// <summary>Escribe una copia en UTF-8: es lo único que FFmpeg entiende seguro, tildes incluidas.</summary>
    public static async Task CopyAsUtf8Async(string source, string target, CancellationToken cancel)
    {
        var bytes = await File.ReadAllBytesAsync(source, cancel).ConfigureAwait(false);
        using var reader = new StreamReader(new MemoryStream(bytes), IsUtf8(bytes) ? Encoding.UTF8 : _old, detectEncodingFromByteOrderMarks: true);
        await File.WriteAllTextAsync(target, await reader.ReadToEndAsync(cancel).ConfigureAwait(false), new UTF8Encoding(false), cancel).ConfigureAwait(false);
    }

    private static bool IsUtf8(byte[] bytes) => System.Text.Unicode.Utf8.IsValid(bytes);

    private static SubtitleTrack ToTrack(string file, string[] marks)
    {
        var isForced = marks.Contains("forced", StringComparer.OrdinalIgnoreCase);
        var language = marks.FirstOrDefault(mark => mark.Length is 2 or 3 || mark.Contains('-'));
        return new SubtitleTrack(file, -1, file, Path.GetExtension(file).TrimStart('.').ToLowerInvariant(), language, null, IsDefault: false, isForced, IsImage: false);
    }

    private static IEnumerable<string> FilesIn(string folder)
    {
        try
        {
            return Directory.EnumerateFiles(folder).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }   // el vídeo se convierte igual, sin ellos
    }
}
