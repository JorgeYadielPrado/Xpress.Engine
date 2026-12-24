using System.Text;

namespace Xpress.Engine.Convert.Tools;

/// <summary>Con qué cuenta este equipo para convertir: si está FFmpeg, cuál es y qué tarjetas sirven.</summary>
internal sealed class ToolsSurvey(ITools tools, Hardware hardware)
{
    public async Task<ToolsInfo> LookAsync(CancellationToken cancel)
    {
        if (!tools.AreThere)
        {
            return new ToolsInfo(false, null, []);
        }

        var answer = await tools.RunAsync(new ToolCommand(Tool.Ffmpeg, ["-version"]), cancel).ConfigureAwait(false);
        var accelerations = await hardware.FindAsync().WaitAsync(cancel).ConfigureAwait(false);
        return new ToolsInfo(answer.IsGood, VersionIn(answer.Output), accelerations);
    }

    /// <summary>Contesta «ffmpeg version 8.0 Copyright (c)…».</summary>
    private static string? VersionIn(byte[] output) =>
        Encoding.UTF8.GetString(output).Split(' ', 4) is [_, _, var number, ..] ? number : null;
}
