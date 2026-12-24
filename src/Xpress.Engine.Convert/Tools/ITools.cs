namespace Xpress.Engine.Convert.Tools;

internal enum Tool { Ffmpeg, Ffprobe }

/// <summary>Algo que pedirle a FFmpeg o a ffprobe.</summary>
/// <param name="Folder">Desde qué carpeta trabaja; null, da igual.</param>
/// <param name="OnLine">Cada línea que escribe, según llega. Sin él, se devuelven juntas al acabar.</param>
/// <param name="Brake">Para pararlo un rato; null, no se puede.</param>
internal sealed record ToolCommand(Tool Tool, IReadOnlyList<string> Arguments, string? Folder = null, Action<string>? OnLine = null, Brake? Brake = null);

/// <summary>Cómo acabó.</summary>
/// <param name="Output">Lo que escribió, si nadie lo fue leyendo.</param>
/// <param name="Errors">Lo último de lo que se quejó.</param>
/// <param name="IsStalled">Dejó de avanzar y se cerró.</param>
internal sealed record ToolResult(int Code, byte[] Output, string Errors, bool IsStalled = false)
{
    public bool IsGood => Code == 0 && !IsStalled;
}

/// <summary>FFmpeg y ffprobe, cada vez en su propio proceso.</summary>
internal interface ITools
{
    /// <summary>Están los dos.</summary>
    public bool AreThere { get; }

    /// <summary>Lo hace y espera a que acabe. Al cancelar, vuelve cuando el proceso ya no existe.</summary>
    public Task<ToolResult> RunAsync(ToolCommand command, CancellationToken cancel);
}
