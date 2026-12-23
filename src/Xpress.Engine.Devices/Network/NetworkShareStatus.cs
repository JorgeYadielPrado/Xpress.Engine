namespace Xpress.Engine.Devices;

/// <summary>Cómo está una carpeta de red registrada.</summary>
/// <param name="Path">La carpeta.</param>
/// <param name="Online">Respondió en la última revisión.</param>
/// <param name="CheckedUtc">Cuándo se revisó por última vez; null si aún no.</param>
/// <param name="Error">Por qué no responde, si se sabe.</param>
internal sealed record NetworkShareStatus(string Path, bool Online, DateTime? CheckedUtc, string? Error);
