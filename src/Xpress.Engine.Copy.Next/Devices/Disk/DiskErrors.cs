using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next;

/// <summary>Qué significa un error de lo que el sistema monta como una carpeta. Se decide por su código.</summary>
internal sealed class DiskErrors(IIoErrors system) : IDeviceErrors
{
    public DeviceFault Of(Exception error) => error switch
    {
        PathTooLongException => new(FaultKind.Permanent, ReasonCode.PathTooLong),
        IOException io when system.PermanentError(io.HResult) is { } code => new(FaultKind.Permanent, code),
        IOException io when system.IsNetworkError(io.HResult) => new(FaultKind.Cut),
        // Lo que desaparece de golpe puede ser un recurso de red que se cayó, sin su raíz.
        FileNotFoundException or DirectoryNotFoundException => new(FaultKind.Cut),
        _ => new(FaultKind.Other),
    };
}
