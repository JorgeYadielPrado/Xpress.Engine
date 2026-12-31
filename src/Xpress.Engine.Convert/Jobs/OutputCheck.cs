using Xpress.Engine.Convert.Media;
using Xpress.Engine.Convert.Planning;

namespace Xpress.Engine.Convert.Jobs;

/// <summary>Si lo convertido está entero. Lo decide lo que hay en el fichero, nunca por qué porcentaje iba.</summary>
internal sealed class OutputCheck(MediaReader reader)
{
    /// <summary>El último trozo de sonido o de imagen no cae justo donde el del original.</summary>
    private static double MarginOf(double seconds) => Math.Clamp(seconds * 0.05, 0.5, 2);

    /// <returns>Por qué no vale; null si está bien.</returns>
    public async Task<ConvertProblem?> FindProblemAsync(string output, MediaFile source, ConvertProfile profile, PickedTracks tracks, CancellationToken cancel)
    {
        // Un fichero de subtítulos no dura: basta con que diga algo.
        if (profile.Format == OutputFormat.Srt)
        {
            return new FileInfo(output) is { Exists: true, Length: > 0 } ? null : ConvertProblem.NoSubtitles;
        }

        var made = await reader.ReadAsync(output, cancel).ConfigureAwait(false);
        if (made.Media is not { } media)
        {
            return made.Problem == ConvertProblem.Stalled ? ConvertProblem.Stalled : ConvertProblem.TracksLost;
        }

        var wantsVideo = FormatRules.Of(profile.Format).Video.Length > 0;
        if (wantsVideo && media.Video is null || media.Audio.Count < tracks.Audio.Count)
        {
            return ConvertProblem.TracksLost;
        }

        if (source.Seconds is not { } seconds || seconds - (media.Seconds ?? 0) <= MarginOf(seconds))
        {
            return null;
        }

        // Si el disco del original se fue a mitad, FFmpeg también acaba «bien»: no es que estuviera cortado.
        return !File.Exists(source.Path) ? ConvertProblem.SourceMissing
            : media.Seconds > 0 ? ConvertProblem.Incomplete
            : ConvertProblem.TracksLost;
    }
}
