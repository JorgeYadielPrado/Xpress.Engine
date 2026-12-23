using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy;

/// <param name="Folder">Dónde guarda lo suyo.</param>
/// <param name="Devices">De dónde salen los dispositivos.</param>
/// <param name="Pipe">Por dónde pide copias la shell; null, no puede.</param>
/// <param name="Throttle">Frena la copia, para ver con calma lo que pasa; null, no.</param>
internal sealed record CopyModuleOptions(string Folder, DeviceSource Devices, string? Pipe = null, IIoThrottle? Throttle = null);
