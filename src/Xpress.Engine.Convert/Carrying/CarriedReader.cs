using System.Text.Json;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Convert.Saving;

namespace Xpress.Engine.Convert.Carrying;

/// <summary>Lee una cola sin fiarse de ella: viene de otro equipo, y cualquiera puede haberla tocado.</summary>
internal static class CarriedReader
{
    private const long _longest = 64L * 1024 * 1024;

    /// <summary>Lo único que se mira de una más nueva.</summary>
    private sealed record Head(int? XpressQueue);

    public static async Task<(CarriedQueue? Queue, CarryProblem? Problem)> ReadAsync(string path, CancellationToken cancel)
    {
        try
        {
            // Leerlo no estorba a quien lo esté poniendo al día.
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            await using var closing = file.ConfigureAwait(false);
            if (file.Length > _longest)
            {
                return (null, CarryProblem.NotAQueue);
            }

            var bytes = new byte[file.Length];
            await file.ReadExactlyAsync(bytes, cancel).ConfigureAwait(false);
            return JsonSerializer.Deserialize<Head>(bytes, SavedJson.Options)?.XpressQueue switch
            {
                > CarriedQueue.Version => (null, CarryProblem.NewerQueue),
                CarriedQueue.Version when JsonSerializer.Deserialize<CarriedQueue>(bytes, SavedJson.Options) is { } queue && IsWhole(queue) => (queue, null),
                _ => (null, CarryProblem.NotAQueue),
            };
        }
        catch (Exception e) when (e is JsonException or ArgumentException) { return (null, CarryProblem.NotAQueue); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return (null, CarryProblem.QueueNotReadable); }
    }

    private static bool IsWhole(CarriedQueue queue) => queue is { Videos: { } videos, Drafts: { } drafts } && videos.All(IsWhole) && drafts.All(IsWhole);

    private static bool IsWhole(CarriedVideo? video) =>
        video is { Under.Length: > 0, Request: { Source.Length: > 0, Output.Length: > 0, Profile: { } profile } }
        && CarriedPaths.NameOf(video.Under).Length > 0
        && profile.Watermark is null or { Image.Length: > 0 }
        && HasNoGaps(video.Request.SubtitleTracks)
        && HasNoGaps(video.Request.AudioTracks)
        && ProfileCheck.BadField(profile) is null;

    private static bool IsWhole(CarriedDraft? draft) =>
        draft is { Source.Length: > 0, Relative.Length: > 0, Choice: { } choice } && HasNoGaps(choice.SubtitleTracks) && HasNoGaps(choice.AudioTracks);

    private static bool HasNoGaps(IReadOnlyList<string>? tracks) => tracks?.Contains(null!) != true;
}
