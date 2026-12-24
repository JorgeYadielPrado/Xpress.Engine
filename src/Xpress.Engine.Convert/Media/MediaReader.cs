using System.Collections.Concurrent;
using System.Text.Json;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Media;

/// <summary>Mira qué hay dentro de un vídeo o un audio.</summary>
internal sealed class MediaReader(ITools tools)
{
    /// <summary>De cuántos se recuerda. Elegir perfil pregunta otra vez por todos los de la lista.</summary>
    private const int _most = 5_000;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<(string Path, long Length, DateTime Written), Probe> _seen = new();

    /// <returns>Lo de dentro o, si no se pudo, por qué.</returns>
    public async Task<Analysis> ReadAsync(string path, CancellationToken cancel)
    {
        if (!tools.AreThere)
        {
            return Failed(ConvertProblem.ToolsMissing);
        }

        if (new FileInfo(path) is not { Exists: true } file)
        {
            return Failed(ConvertProblem.SourceMissing);
        }

        var key = (path, file.Length, file.LastWriteTimeUtc);
        if (_seen.TryGetValue(key, out var known))
        {
            return Built(path, file.Length, known);
        }

        var result = await tools.RunAsync(
            new ToolCommand(Tool.Ffprobe, ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", path]), cancel).ConfigureAwait(false);
        if (result.IsStalled)
        {
            return Failed(ConvertProblem.Stalled);
        }

        if (!result.IsGood || Parse(result.Output) is not { Streams.Count: > 0 } probe)
        {
            return Failed(ConvertProblem.NotMedia, result.Errors);
        }

        if (_seen.Count >= _most)
        {
            _seen.Clear();
        }

        _seen[key] = probe;
        return Built(path, file.Length, probe);
    }

    private static Analysis Built(string path, long length, Probe probe)
    {
        var media = MediaBuilder.Build(path, length, probe);
        return media.Video is null && media.Audio.Count == 0 ? Failed(ConvertProblem.NotMedia) : new Analysis(media);
    }

    private static Analysis Failed(ConvertProblem problem, string? detail = null) => new(null, Problem: problem, Detail: detail is "" ? null : detail);

    private static Probe? Parse(byte[] output)
    {
        try
        {
            return JsonSerializer.Deserialize<Probe>(output, _json);
        }
        catch (JsonException) { return null; }   // ffprobe acabó bien y no dijo nada que se entienda: no es un vídeo
    }
}
