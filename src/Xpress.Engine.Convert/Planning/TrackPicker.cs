using Xpress.Engine.Convert.Media;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Las pistas que van.</summary>
/// <param name="Audio">La principal, primero.</param>
/// <param name="Burned">Los subtítulos que se pegan en la imagen.</param>
/// <param name="Kept">Los que van como pistas, el principal primero.</param>
internal sealed record PickedTracks(IReadOnlyList<AudioTrack> Audio, SubtitleTrack? Burned, IReadOnlyList<SubtitleTrack> Kept)
{
    /// <summary>Todos, el principal primero.</summary>
    public IEnumerable<SubtitleTrack> Subtitles => Burned is null ? Kept : Kept.Prepend(Burned);
}

/// <summary>Qué sonido y qué subtítulos van: los que se pidieron o, si no se dijo, los que toquen por idioma.</summary>
internal static class TrackPicker
{
    /// <returns>Las pistas, o null si una de las pedidas no está. Si el formato puede con ellas lo dice <see cref="Feasible"/>.</returns>
    public static PickedTracks? Pick(MediaFile media, ConvertRequest request)
    {
        var profile = request.Profile;
        var audio = request.AudioTracks is { } sounds ? Find(media.Audio, sounds, one => one.Id) : AudioOf(media, profile.Audio ?? new());
        if (audio is null)
        {
            return null;
        }

        var subtitles = request.SubtitleTracks is { } texts ? Find(media.Subtitles, texts, one => one.Id) : SubtitlesOf(media, audio, profile);
        if (subtitles is null)
        {
            return null;
        }

        // Quien los ha elegido quiere ver el primero sin buscarlo en el menú.
        if (request.SubtitleTracks is not null && subtitles is [var main, .. var others])
        {
            subtitles = [main with { IsDefault = true }, .. others];
        }

        return profile.Format switch
        {
            OutputFormat.Srt => new PickedTracks([], null, [.. subtitles.Take(1)]),
            OutputFormat.Mp3 => new PickedTracks([.. audio.Take(1)], null, []),
            _ when profile.Subtitles?.Mode == SubtitleMode.Burn => new PickedTracks(audio, subtitles.FirstOrDefault(), [.. subtitles.Skip(1)]),
            _ => new PickedTracks(audio, null, subtitles),
        };
    }

    /// <summary>Las pedidas, en su orden; null si falta alguna.</summary>
    private static List<T>? Find<T>(IReadOnlyList<T> tracks, IReadOnlyList<string> ids, Func<T, string> idOf) where T : class
    {
        var found = ids.Distinct().Select(id => tracks.FirstOrDefault(one => idOf(one) == id)).OfType<T>().ToList();
        return found.Count == ids.Distinct().Count() ? found : null;
    }

    private static List<AudioTrack> AudioOf(MediaFile media, AudioProfile profile) => MainAudio(media, profile) switch
    {
        null => [],
        var main when profile.KeepAll => [main, .. media.Audio.Where(one => one != main)],
        var main => [main],
    };

    private static List<SubtitleTrack> SubtitlesOf(MediaFile media, IReadOnlyList<AudioTrack> audio, ConvertProfile profile)
    {
        var wanted = profile.Subtitles ?? new();
        if (profile.Format == OutputFormat.Srt)
        {
            return Best(media.Subtitles.Where(one => !one.IsImage), wanted.Languages) is { } text ? [text] : [];
        }

        var main = wanted.Mode == SubtitleMode.None ? null : MainSubtitle(media, audio.FirstOrDefault(), wanted);
        return wanted.Mode switch
        {
            SubtitleMode.Burn when main is not null => [main],
            SubtitleMode.Keep => [.. media.Subtitles.Where(one => FormatRules.Keeps(profile.Format, one)).OrderByDescending(one => one == main)],
            _ => [],
        };
    }

    private static AudioTrack? MainAudio(MediaFile media, AudioProfile profile) => media.Audio
        .OrderBy(one => Languages.Rank(one.Language, profile.Languages)).ThenByDescending(one => one.IsDefault).FirstOrDefault();

    /// <summary>Quien ya oye la película en su idioma solo necesita los forzados: el cartel, o lo que se dice en otra lengua.</summary>
    private static SubtitleTrack? MainSubtitle(MediaFile media, AudioTrack? audio, SubtitleProfile profile)
    {
        var isUnderstood = Languages.Rank(audio?.Language, profile.Languages) != int.MaxValue;
        var wanted = media.Subtitles.Where(one => profile.Languages is null or [] || Languages.Rank(one.Language, profile.Languages) != int.MaxValue
            || one is { File: not null, Language: null });   // uno suelto al lado se puso ahí para verlo
        return Best(wanted.Where(one => one.IsForced == isUnderstood), profile.Languages);
    }

    private static SubtitleTrack? Best(IEnumerable<SubtitleTrack> tracks, IReadOnlyList<string>? languages) => tracks
        .OrderBy(one => Languages.Rank(one.Language, languages)).ThenBy(one => one.IsForced).ThenByDescending(one => one.File is not null).FirstOrDefault();
}
