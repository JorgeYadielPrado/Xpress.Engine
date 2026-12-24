using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>Cómo se cuenta un fallo de E/S de un intento. Qué significa cada error lo dice su aparato (<see cref="IDeviceErrors"/>).</summary>
internal sealed class AttemptErrors(IDevices devices)
{
    /// <summary>Lo que un intento puede encontrarse. Lo demás también lo hace fallar, y además se deja constancia.</summary>
    public static bool IsExpected(Exception e) =>
        e is OperationCanceledException or IOException or UnauthorizedAccessException or NotSupportedException;

    /// <summary>
    /// El fallo de un intento. Cortado al cerrar el motor: cancelado con <see cref="ReasonCode.EngineClosed"/>.
    /// Cortado por otra cosa (pausa, cancelar): cancelado sin razón; quien lo cortó decide qué sigue.
    /// </summary>
    /// <param name="paths">Las rutas que tocaba: el error es de uno de esos aparatos.</param>
    public WriteFailed Of(TransferId id, Exception e, IReadOnlyList<string> paths, CancellationToken closing)
    {
        if (closing.IsCancellationRequested)
        {
            return new WriteFailed(id, ReasonCode.EngineClosed, null, Cancelled: true);
        }

        if (e is OperationCanceledException)
        {
            return new WriteFailed(id, ReasonCode.Other, null, Cancelled: true);
        }

        if (e is ReasonException { Code: ReasonCode.HelperMismatch })
        {
            return new WriteFailed(id, ReasonCode.HelperMismatch, null, Cancelled: true);
        }

        if (e is SourceStalledException stalled)
        {
            return new WriteFailed(id, stalled.Code, stalled.Detail, Cancelled: false, Network: true);   // antes de nada, se mira el origen
        }
        // El propio aparato dice que no es cosa del fichero: está ocupado, o ya no atiende.
        if (paths.Select(p => devices.At(p).Errors.Of(e)).FirstOrDefault(f => f.Kind is FaultKind.Busy or FaultKind.Gone) is { Kind: not FaultKind.Other } said)
        {
            return new WriteFailed(id, said.Code, null, Cancelled: false, Device: said.Kind);
        }

        if (e is ReasonException reason)
        {
            return new WriteFailed(id, reason.Code, reason.Detail, Cancelled: false, Permanent: reason.Code == ReasonCode.UnbufferedNotSupported);
        }

        var fault = paths.Select(p => devices.At(p).Errors.Of(e)).FirstOrDefault(f => f.Kind != FaultKind.Other);
        return fault.Kind == FaultKind.Permanent ? new WriteFailed(id, fault.Code, null, Cancelled: false, Permanent: true)
            : new WriteFailed(id, ReasonCode.Other, e.Message, Cancelled: false, Network: fault.Kind == FaultKind.Cut);
    }
}
