using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>Cómo se cuenta un fallo de E/S de un intento.</summary>
internal sealed class AttemptErrors(IIoErrors system)
{
    /// <summary>Lo que un intento puede encontrarse; lo demás es un error del motor y no se traga.</summary>
    public static bool IsExpected(Exception e) =>
        e is OperationCanceledException or IOException or UnauthorizedAccessException or NotSupportedException;

    /// <summary>
    /// El fallo de un intento. Cortado al cerrar el motor: cancelado con <see cref="ReasonCode.EngineClosed"/>.
    /// Cortado por otra cosa (pausa, cancelar): cancelado sin razón; quien lo cortó decide qué sigue.
    /// Un error definitivo (disco lleno, nombre no válido, ruta larga…) lo dice su código: no se reintenta.
    /// </summary>
    public WriteFailed Of(TransferId id, Exception e, CancellationToken closing) => e switch
    {
        _ when closing.IsCancellationRequested => new WriteFailed(id, ReasonCode.EngineClosed, null, Cancelled: true),
        OperationCanceledException => new WriteFailed(id, ReasonCode.Other, null, Cancelled: true),
        ReasonException { Code: ReasonCode.HelperMismatch } => new WriteFailed(id, ReasonCode.HelperMismatch, null, Cancelled: true),
        ReasonException reason => new WriteFailed(id, reason.Code, reason.Detail, Cancelled: false),
        PathTooLongException => new WriteFailed(id, ReasonCode.PathTooLong, null, Cancelled: false, Permanent: true),
        IOException io when system.PermanentError(io.HResult) is { } code => new WriteFailed(id, code, null, Cancelled: false, Permanent: true),
        IOException io when system.IsNetworkError(io.HResult) => new WriteFailed(id, ReasonCode.Other, e.Message, Cancelled: false, Network: true),
        // Lo que desaparece de golpe puede ser un recurso de red que se cayó (sin su raíz): se mira antes de gastar.
        FileNotFoundException or DirectoryNotFoundException => new WriteFailed(id, ReasonCode.Other, e.Message, Cancelled: false, Network: true),
        _ => new WriteFailed(id, ReasonCode.Other, e.Message, Cancelled: false),
    };
}
