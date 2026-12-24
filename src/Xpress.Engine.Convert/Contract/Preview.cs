namespace Xpress.Engine.Convert;

/// <summary>Cómo quedará un vídeo.</summary>
/// <param name="Image">En JPEG; null si no se pudo.</param>
/// <param name="Detail">De qué se quejó FFmpeg.</param>
internal sealed record Preview(byte[]? Image, ConvertProblem? Problem, string? Detail = null);
