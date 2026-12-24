using Xpress.Engine.Convert.Media;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Jobs;

/// <summary>
/// La carpeta de un trabajo, donde se dejan los subtítulos en UTF-8 y con un nombre sencillo: FFmpeg lee sus filtros con sus propias reglas,
/// y ahí una coma o una comilla del nombre del vídeo rompería la orden. Se borra al acabar.
/// </summary>
internal sealed class WorkFolder : IDisposable
{
    private const string _burned = "burned";

    public WorkFolder(string above)
    {
        FullPath = Path.Combine(above, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(FullPath);
    }

    public string FullPath { get; }

    /// <summary>Quita lo que dejó a medias un cierre de golpe.</summary>
    public static void ForgetLeftovers(string above)
    {
        if (Directory.Exists(above))
        {
            Remove(above);
        }
    }

    /// <returns>Lo preparado o, si no se pudo, lo que contestó FFmpeg.</returns>
    public async Task<(PreparedFiles Files, ToolResult? Failure)> PrepareAsync(MediaFile media, PickedTracks tracks, ITools tools, Brake brake, CancellationToken cancel)
    {
        string? burned = null;
        if (tracks.Burned is { IsImage: false } text)
        {
            burned = _burned + ExtensionOf(text);
            var result = await BringAsync(media, text, burned, tools, brake, cancel).ConfigureAwait(false);
            if (result is { IsGood: false })
            {
                return (PreparedFiles.None, result);
            }
        }

        var kept = new Dictionary<SubtitleTrack, string>();
        foreach (var file in tracks.Kept.Where(one => one.File is not null))
        {
            var name = $"kept{kept.Count}.{file.Codec}";
            await SubtitleFiles.CopyAsUtf8Async(file.File!, Path.Combine(FullPath, name), cancel).ConfigureAwait(false);
            kept.Add(file, name);
        }

        return (new PreparedFiles(burned, kept), null);
    }

    /// <summary>Un texto cualquiera que se ve todo el rato, para enseñar la letra.</summary>
    public async Task<string> WriteSampleAsync(string text, CancellationToken cancel)
    {
        const string name = _burned + ".srt";
        await File.WriteAllTextAsync(Path.Combine(FullPath, name), $"1\n00:00:00,000 --> 99:00:00,000\n{text}\n", cancel).ConfigureAwait(false);
        return name;
    }

    private async Task<ToolResult?> BringAsync(MediaFile media, SubtitleTrack text, string name, ITools tools, Brake brake, CancellationToken cancel)
    {
        if (text.File is { } file)
        {
            await SubtitleFiles.CopyAsUtf8Async(file, Path.Combine(FullPath, name), cancel).ConfigureAwait(false);
            return null;
        }

        return await tools.RunAsync(new ToolCommand(Tool.Ffmpeg, CommandBuilder.Extract(media, text, name), FullPath, _ => { }, brake), cancel).ConfigureAwait(false);
    }

    /// <summary>Los que traen su propio estilo lo conservan.</summary>
    private static string ExtensionOf(SubtitleTrack subtitle) => subtitle.Codec is "ass" or "ssa" ? ".ass" : subtitle.Codec == "vtt" ? ".vtt" : ".srt";

    public void Dispose() => Remove(FullPath);

    private static void Remove(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // son unos textos: se borran al volver a arrancar
    }
}
