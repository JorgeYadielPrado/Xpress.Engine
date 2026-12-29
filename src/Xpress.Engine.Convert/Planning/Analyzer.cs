using Xpress.Engine.Convert.Media;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Mira un fichero y dice qué saldría de él con lo que se pide, sin convertir nada.</summary>
internal sealed class Analyzer(MediaReader reader)
{
    /// <param name="most">Cuántos a la vez.</param>
    public async Task<IReadOnlyList<Analysis>> AnalyzeAsync(IReadOnlyList<ConvertRequest> requests, int most, CancellationToken cancel)
    {
        var found = new Analysis[requests.Count];
        await Parallel.ForAsync(0, requests.Count, new ParallelOptions { MaxDegreeOfParallelism = most, CancellationToken = cancel },
            async (at, stop) => found[at] = await AnalyzeAsync(requests[at], stop).ConfigureAwait(false)).ConfigureAwait(false);
        return found;
    }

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
