namespace Xpress.Engine.Devices.Platforms;

/// <summary>
/// Un intento de montar un disco: el nodo (<c>/dev/sdb1</c>), si se montó, si no respondió a tiempo
/// y, si falló, lo que dijo el sistema.
/// </summary>
internal sealed record MountAttempt(string Device, bool Mounted, bool TimedOut, string? Detail);
