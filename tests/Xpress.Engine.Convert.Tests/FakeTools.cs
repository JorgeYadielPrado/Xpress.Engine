using System.Collections.Concurrent;
using System.Text;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert.Tests;

/// <summary>FFmpeg de mentira: contesta lo que se le diga y apunta lo que se le pide. Para la cola, sin convertir nada.</summary>
internal sealed class FakeTools : ITools
{
    private readonly Lock _sync = new();
    private int _running;

    public bool AreThere { get; set; } = true;

    /// <summary>Lo que dura cada fichero, por su nombre. De serie, 100 segundos.</summary>
    public Func<string, double> SecondsOf { get; set; } = _ => 100;

    /// <summary>Lo que hace antes de contestar qué hay en un fichero, con su nombre. De serie, nada.</summary>
    public Func<string, CancellationToken, Task> Look { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Los que se miraron, según acabaron.</summary>
    public ConcurrentQueue<string> Looked { get; } = [];

    /// <summary>Lo que hace al convertir. De serie, escribe el resultado y acaba bien.</summary>
    public Func<ToolCommand, CancellationToken, Task<ToolResult>> Convert { get; set; } = (command, _) => Task.FromResult(Written(command));

    /// <summary>Las órdenes de convertir, según llegaron.</summary>
    public List<IReadOnlyList<string>> Conversions { get; } = [];

    /// <summary>Las más que hubo a la vez.</summary>
    public int MostAtOnce { get; private set; }

    public static ToolResult Good { get; } = new(0, [], "");

    public static ToolResult Bad(string why) => new(1, [], why);

    public static ToolResult Written(ToolCommand command)
    {
        File.WriteAllBytes(command.Arguments[^1], new byte[500]);
        return Good;
    }

    public async Task<ToolResult> RunAsync(ToolCommand command, CancellationToken cancel)
    {
        if (command.Tool == Tool.Ffprobe)
        {
            var name = Path.GetFileName(command.Arguments[^1]);
            await Look(name, cancel);
            Looked.Enqueue(name);
            return new ToolResult(0, Encoding.UTF8.GetBytes(Probe(command.Arguments[^1])), "");
        }

        if (command.Arguments.Contains("lavfi"))
        {
            return Bad("no card");
        }

        lock (_sync)
        {
            Conversions.Add(command.Arguments);
            MostAtOnce = Math.Max(MostAtOnce, ++_running);
        }

        try
        {
            return await Convert(command, cancel);
        }
        finally
        {
            lock (_sync)
            {
                _running--;
            }
        }
    }

    private string Probe(string path) => $$"""
        {
          "streams": [
            { "index": 0, "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080, "avg_frame_rate": "25/1", "bit_rate": "5000000" },
            { "index": 1, "codec_type": "audio", "codec_name": "aac", "channels": 2, "sample_rate": "48000", "tags": { "language": "eng" } },
            { "index": 2, "codec_type": "audio", "codec_name": "aac", "channels": 2, "sample_rate": "48000", "tags": { "LANGUAGE": "spa" } }
          ],
          "format": { "duration": "{{SecondsOf(Path.GetFileName(path)).ToString(System.Globalization.CultureInfo.InvariantCulture)}}" }
        }
        """;
}
