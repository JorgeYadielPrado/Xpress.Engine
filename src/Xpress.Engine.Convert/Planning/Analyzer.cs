using Xpress.Engine.Convert.Media;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Mira un fichero y dice qué saldría de él con lo que se pide, sin convertir nada.</summary>
internal sealed class Analyzer(MediaReader reader)
{
    public async Task<Analysis> AnalyzeAsync(ConvertRequest request, CancellationToken cancel)
    {
        var found = await reader.ReadAsync(request.Source, cancel).ConfigureAwait(false);
        if (found.Media is not { } media)
        {
            return found;
        }

        if (Feasible.FindProblem(media, request, out var tracks) is { } problem)
        {
            return found with { Problem = problem };
        }

        return found with
        {
            Estimate = SizeGuess.Of(media, request.Profile, tracks!),
            AudioTracks = [.. tracks!.Audio.Select(one => one.Id)],
            SubtitleTracks = [.. tracks.Subtitles.Select(one => one.Id)],
        };
    }
}
