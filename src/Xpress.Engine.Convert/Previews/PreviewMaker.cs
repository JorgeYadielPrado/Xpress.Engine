using Xpress.Engine.Convert.Jobs;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Previews;

/// <summary>Saca un fotograma de un vídeo tal como quedará con un perfil.</summary>
internal sealed class PreviewMaker(ITools tools, MediaReader reader, string workFolder)
{
    /// <summary>Una que tarda más ya no la espera nadie.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(30);

    /// <summary>Si no se dice en qué momento: pasada la entrada.</summary>
    private const double _pastTheIntro = 0.2;

    public async Task<Preview> MakeAsync(string source, ConvertProfile profile, double? second, string? sample, CancellationToken cancel)
    {
        var found = await reader.ReadAsync(source, cancel).ConfigureAwait(false);
        if (found.Media is not { } media)
        {
            return new Preview(null, found.Problem);
        }

        if (FindProblem(media, source, profile) is { } problem)
        {
            return new Preview(null, problem);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(_patience);
        try
        {
            return await DrawAsync(media, profile, second ?? (media.Seconds ?? 0) * _pastTheIntro, sample, limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return new Preview(null, ConvertProblem.Stalled);
        }
    }

    private static ConvertProblem? FindProblem(MediaFile media, string source, ConvertProfile profile)
    {
        if (media.Video is null || FormatRules.Of(profile.Format).Video.Length == 0)
        {
            return ConvertProblem.NoVideo;
        }

        return Feasible.FindProblem(media, new ConvertRequest(source, "", profile, Subtitle: ConvertRequest.NoSubtitle), out _);
    }

    private async Task<Preview> DrawAsync(MediaFile media, ConvertProfile profile, double second, string? sample, CancellationToken cancel)
    {
        using var folder = new WorkFolder(workFolder);
        var text = sample is null ? null : await folder.WriteSampleAsync(sample, cancel).ConfigureAwait(false);
        var command = new ToolCommand(Tool.Ffmpeg, CommandBuilder.Preview(media, profile, text, second), folder.FullPath);
        var made = await tools.RunAsync(command, cancel).ConfigureAwait(false);
        return made is { IsGood: true, Output.Length: > 0 }
            ? new Preview(made.Output, null)
            : new Preview(null, ConvertProblem.ToolFailed, made.Errors);
    }
}
