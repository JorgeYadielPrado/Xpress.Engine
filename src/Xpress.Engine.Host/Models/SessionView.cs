namespace Xpress.Engine.Host.Models;

/// <summary>Resumen de una sesión sin terminar o guardada, para enseñarla.</summary>
internal sealed record SessionView(string? Name, DateTime SavedAt, IReadOnlyList<SessionDeviceView> Devices, int Files, long Bytes);

internal sealed record SessionDeviceView(string Root, string Name, int Files, long Bytes);
