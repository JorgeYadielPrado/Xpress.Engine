using System.Text;
using Xpress.Engine.Convert.Tools;
using Xpress.Engine.Copy.Tests;

namespace Xpress.Engine.Convert.Tests;

/// <summary>
/// Vídeos cortos hechos con FFmpeg, una vez para todas las pruebas que lo usan de verdad. Está donde diga <c>XPRESS_FFMPEG</c> o donde lo tenga el
/// sistema; sin él, esas pruebas se saltan diciéndolo.
/// </summary>
public sealed class Samples : IAsyncLifetime
{
    public const int Seconds = 4;

    private readonly TempDir _dir = new("samples");

    internal static string? ToolsFolder { get; } = Environment.GetEnvironmentVariable("XPRESS_FFMPEG");

    internal static ProcessTools Tools { get; } = new(new ConvertOptions { Folder = "", ToolsFolder = ToolsFolder });

    /// <summary>Con dos sonidos (inglés y español) y dos subtítulos dentro (español y español forzado). Su nombre lleva de todo.</summary>
    internal string Rich => Path.Combine(_dir.Path, "Cap 1 [x'], é; 100%.mkv");

    /// <summary>Todo negro, y a su lado un «.es.srt» escrito como lo hacía Windows.</summary>
    internal string Dark => Path.Combine(_dir.Path, "negro.mp4");

    /// <summary>Un cuadrado blanco.</summary>
    internal string Logo => Path.Combine(_dir.Path, "logo.png");

    /// <summary>El primero, cortado por la mitad como una descarga sin terminar.</summary>
    internal string Broken => Path.Combine(_dir.Path, "cortado.mkv");

    public async ValueTask InitializeAsync()
    {
        if (!Tools.AreThere)
        {
            return;
        }

        const string subtitles = "1\n00:00:00,000 --> 00:00:04,000\n{0}\n";
        var (all, forced) = (Path.Combine(_dir.Path, "all.txt"), Path.Combine(_dir.Path, "forced.txt"));
        await File.WriteAllTextAsync(all, string.Format(subtitles, "Hola"));
        await File.WriteAllTextAsync(forced, string.Format(subtitles, "Cartel"));
        await File.WriteAllBytesAsync(Path.Combine(_dir.Path, "negro.es.srt"), Encoding.Latin1.GetBytes(string.Format(subtitles, "MAÑANA")));
        await Task.WhenAll(
            MakeAsync(
                ["-f", "lavfi", "-i", $"testsrc2=s=640x360:r=25:d={Seconds}", "-f", "lavfi", "-i", $"sine=440:d={Seconds}", "-f", "lavfi", "-i", $"sine=880:d={Seconds}",
                "-f", "srt", "-i", all, "-f", "srt", "-i", forced, "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-map", "4", "-c:v", "libx264", "-preset", "ultrafast",
                "-c:a", "aac", "-c:s", "srt", "-metadata:s:a:0", "language=eng", "-metadata:s:a:1", "language=spa", "-metadata:s:s:0", "language=spa",
                "-metadata:s:s:1", "language=spa", "-disposition:s:1", "forced", "-metadata", "title=www.publicidad.com", Rich]),
            MakeAsync(["-f", "lavfi", "-i", $"color=black:s=640x360:r=25:d={Seconds}", "-f", "lavfi", "-i", $"sine=440:d={Seconds}", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", Dark]),
            MakeAsync(["-f", "lavfi", "-i", "color=white:s=100x100", "-frames:v", "1", Logo]));
        var whole = await File.ReadAllBytesAsync(Rich);
        await File.WriteAllBytesAsync(Broken, whole[..(whole.Length / 2)]);
    }

    /// <summary>La luz de cada punto (0 a 255) de una imagen de 640 × 360, fila a fila.</summary>
    /// <param name="second">En qué momento del vídeo; null si es una foto.</param>
    internal static async Task<byte[]> LightAsync(string video, int? second)
    {
        var frame = await Tools.RunAsync(new ToolCommand(Tool.Ffmpeg,
            ["-v", "error", .. second is { } at ? ["-ss", $"{at}"] : (string[])[], "-i", video, "-frames:v", "1", "-vf", "scale=640:360", "-pix_fmt", "gray", "-f", "rawvideo", "pipe:1"]), default);
        return frame.Output;
    }

    private static async Task MakeAsync(string[] arguments)
    {
        var made = await Tools.RunAsync(new ToolCommand(Tool.Ffmpeg, ["-v", "error", "-y", .. arguments]), default);
        if (!made.IsGood)
        {
            throw new InvalidOperationException(made.Errors);
        }
    }

    public ValueTask DisposeAsync()
    {
        _dir.Dispose();
        return default;
    }
}
