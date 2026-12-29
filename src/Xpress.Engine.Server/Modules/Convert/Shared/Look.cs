using Xpress.Engine.Convert;

namespace Xpress.Engine.Server.Modules.Convert.Shared;

/// <summary>Lo que se sabe de un fichero y qué saldría de él.</summary>
/// <param name="Media">Null si no se pudo leer.</param>
/// <param name="AudioTracks">Las pistas que irían, la principal primero.</param>
/// <param name="SubtitleTracks">Los subtítulos que irían, el principal primero.</param>
/// <param name="Problem">Por qué no se puede; null si se puede.</param>
internal sealed record Look(
    MediaFile? Media, SizeEstimate? Estimate, IReadOnlyList<string> AudioTracks, IReadOnlyList<string> SubtitleTracks, Problem? Problem)
{
    public static Look Of(Analysis seen, ConvertErrors errors) =>
        new(seen.Media, seen.Estimate, seen.AudioTracks ?? [], seen.SubtitleTracks ?? [], errors.Tell(seen.Problem, seen.Detail));
}
