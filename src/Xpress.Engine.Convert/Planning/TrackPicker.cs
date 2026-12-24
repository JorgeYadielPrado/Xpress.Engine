using Xpress.Engine.Convert.Media;

namespace Xpress.Engine.Convert.Planning;

/// <summary>Las pistas que van.</summary>
/// <param name="Audio">La principal, primero.</param>
/// <param name="Burned">Los subtítulos que se pegan en la imagen.</param>
/// <param name="Kept">Los que van como pistas, el principal primero.</param>
internal sealed record PickedTracks(IReadOnlyList<AudioTrack> Audio, SubtitleTrack? Burned, IReadOnlyList<SubtitleTrack> Kept);

/// <summary>Qué sonido y qué subtítulos van: los que se pidieron o, si no se dijo, los que toquen por idioma.</summary>
internal static class TrackPicker
{
    /// <returns>Las pistas, o null si una de las pedidas no está.</returns>
    public static PickedTracks? Pick(MediaFile media, ConvertRequest request)
    {
        var (audioProfile, subtitles) = (request.Profile.Audio ?? new(), request.Profile.Subtitles ?? new());
        var main = request.Audio is null ? MainAudio(media, audioProfile) : media.Audio.FirstOrDefault(one => one.Id == request.Audio);
        if (request.Audio is not null && main is null)
        {
            return null;
        }

        var isSrt = request.Profile.Format == OutputFormat.Srt;
        SubtitleTrack? subtitle = null;
        if (request.Subtitle is not (null or ConvertRequest.NoSubtitle))
        {
            subtitle = media.Subtitles.FirstOrDefault(one => one.Id == request.Subtitle);
            if (subtitle is null)
            {
                return null;
            }
        }
        else if (request.Subtitle is null && (isSrt || subtitles.Mode != SubtitleMode.None))
        {
            subtitle = isSrt ? Best(media.Subtitles.Where(one => !one.IsImage), subtitles.Languages) : MainSubtitle(media, main, subtitles);
        }

        IReadOnlyList<AudioTrack> audio = main is null ? [] : audioProfile.KeepAll ? [main, .. media.Audio.Where(one => one != main)] : [main];
        return subtitles.Mode switch
        {
            _ when isSrt => new PickedTracks([], null, subtitle is null ? [] : [subtitle]),
            SubtitleMode.Burn => new PickedTracks(audio, subtitle, []),
            SubtitleMode.Keep when request.Subtitle != ConvertRequest.NoSubtitle && FormatRules.Of(request.Profile.Format).KeepsSubtitles =>
                new PickedTracks(audio, null, [.. Keepable(media, request.Profile.Format).OrderByDescending(one => one == subtitle)]),
            _ => new PickedTracks(audio, null, []),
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

    /// <summary>Un MP4 solo guarda subtítulos de texto.</summary>
    private static IEnumerable<SubtitleTrack> Keepable(MediaFile media, OutputFormat format) =>
        media.Subtitles.Where(one => !one.IsImage || format == OutputFormat.Mkv);
}
