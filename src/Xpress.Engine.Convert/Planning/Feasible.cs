namespace Xpress.Engine.Convert.Planning;

/// <summary>Si de lo que hay en el fichero puede salir lo que se pide.</summary>
internal static class Feasible
{
    /// <param name="tracks">Las pistas que irían; null si no puede ser.</param>
    /// <returns>Por qué no; null si se puede.</returns>
    public static ConvertProblem? FindProblem(MediaFile media, ConvertRequest request, out PickedTracks? tracks)
    {
        var (profile, rule) = (request.Profile, FormatRules.Of(request.Profile.Format));
        tracks = null;
        if (!FormatRules.Admits(profile))
        {
            return ConvertProblem.CodecNotInFormat;
        }

        if (rule.Video.Length > 0 && media.Video is null)
        {
            return ConvertProblem.NoVideo;
        }

        if (profile.Watermark is { } mark && !File.Exists(mark.Image))
        {
            return ConvertProblem.WatermarkMissing;
        }

        tracks = TrackPicker.Pick(media, request);
        if (tracks is null)
        {
            return ConvertProblem.TrackMissing;
        }

        if (profile.Format == OutputFormat.Mp3 && tracks.Audio.Count == 0)
        {
            return ConvertProblem.NoAudio;
        }

        if (tracks.Kept.Any(one => !FormatRules.Keeps(profile.Format, one)))
        {
            return ConvertProblem.SubtitleNotInFormat;
        }

        return profile.Format == OutputFormat.Srt && tracks.Kept.Count == 0 ? ConvertProblem.NoSubtitles : null;
    }
}
