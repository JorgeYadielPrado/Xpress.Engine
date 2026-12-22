using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino copia él solo un fichero entero (copia directa de un pequeño, o destino aislado): lee el
/// origen y lo escribe de forma segura, a un parcial verificado y renombrado al final. Contesta con
/// <c>WriteFinished</c> o <c>WriteFailed</c>. Va después de lo que ese destino ya tenga pendiente.
/// </summary>
/// <param name="Root">La raíz del destino: si no existe, no se escribe (el motor nunca la crea).</param>
/// <param name="SmallLimit">Por debajo de esto se copia de una vez.</param>
internal sealed record WriteFile(TransferId Id, TargetId Target, string Root, string Source, string Destination, long SmallLimit) : IEffect;

/// <summary>Un destino de una lectura compartida: a dónde va lo leído.</summary>
/// <param name="Capacity">Trozos que su carril puede tener leídos y sin escribir: lleno, el lector lo espera.</param>
internal sealed record LaneSpec(TransferId Id, TargetId Target, string Root, string Destination, int Capacity);

/// <summary>
/// El lector del volumen lee un fichero una sola vez y reparte cada trozo a todos sus destinos (un
/// carril por destino, que lo escribe en su turno). Al acabar de leer manda <c>SharedReadDone</c>; cada
/// carril contesta por su cuenta con <c>WriteFinished</c> o <c>WriteFailed</c>.
/// </summary>
/// <param name="Volume">El disco del que se lee.</param>
/// <param name="Budget">
/// Trozos de RAM reservados para esta lectura antes de empezarla: nunca tiene más en uso, y solo espera
/// a que sus propios carriles los suelten (nunca a la RAM de otra lectura).
/// </param>
/// <param name="KeepFreeRam">RAM del sistema que no se ocupa: con menos libre, el lector espera a sus carriles.</param>
/// <param name="Original">
/// Lo lee un disco que ayuda: la fecha del original, que es la que se deja en los destinos. Si no lo puede leer, no es
/// un fallo de nadie: vuelve a la cola y lo lee el original.
/// </param>
internal sealed record ReadShared(long Id, string Volume, string Source, long Length, IReadOnlyList<LaneSpec> Lanes, int Budget, long KeepFreeRam, DateTime? Original = null) : IEffect;

/// <summary>Cortar ya todo lo que un destino escribe o tiene encadenado (pausa en el acto).</summary>
internal sealed record StopTarget(TargetId Target) : IEffect;

/// <summary>Cortar la escritura de una transferencia (cancelada mientras se copiaba).</summary>
internal sealed record StopTransfer(TransferId Id) : IEffect;

/// <summary>A quién se le dice lo que se va escribiendo. Lo llaman muchos hilos, tras cada trozo: vuelve al momento.</summary>
internal interface IWriteMeter
{
    /// <param name="upTo">Lo escrito de ese fichero en este intento.</param>
    void Wrote(TargetId target, TransferId transfer, int bytes, long upTo);

    /// <summary>
    /// Se le pide algo al dispositivo de un destino (un trozo, asegurar lo escrito): hasta que se suelta, se espera a que
    /// conteste. Un destino hace una cosa cada vez.
    /// </summary>
    IDisposable Asks(TargetId target);
}
