using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// Un destino copia él solo, de una vez, uno pequeño: de forma segura, a un parcial verificado y renombrado al final. Contesta
/// con <c>WriteFinished</c> o <c>WriteFailed</c>. Va después de lo que ese destino ya tenga pendiente.
/// </summary>
/// <param name="Root">La raíz del destino: si no existe, no se escribe (el motor nunca la crea).</param>
/// <param name="Length">Lo que medía al planificarlo.</param>
internal sealed record WriteFile(TransferId Id, TargetId Target, string Root, string Source, string Destination, long Length) : IEffect;

/// <summary>Un destino aislado copia un fichero con su propio lector. Contesta y se encadena como <see cref="WriteFile"/>.</summary>
/// <param name="How">Su trozo y su RAM.</param>
internal sealed record CopyIsolated(TransferId Id, TargetId Target, string Root, string Source, string Destination, long Length, IsolatedRead How, WriteMode Write) : IEffect;

/// <summary>Un destino de una lectura: a dónde va lo leído.</summary>
/// <param name="Capacity">Trozos que su carril puede tener leídos y sin escribir: lleno, el lector lo espera.</param>
/// <param name="From">Desde qué byte: lo de antes ya está en su parcial (<see cref="KeptParts"/>).</param>
/// <param name="MaxHeld">
/// Con la RAM limitada, los bytes leídos y sin escribir que su destino puede tener sumando todos sus ficheros. Null: sin tope.
/// </param>
internal sealed record LaneSpec(TransferId Id, TargetId Target, string Root, string Destination, int Capacity, WriteMode Write = WriteMode.Buffered, long? MaxHeld = null, long From = 0);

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
/// <param name="From">Desde qué byte se lee.</param>
internal sealed record ReadShared(long Id, string Volume, string Source, long Length, IReadOnlyList<LaneSpec> Lanes, int Budget, long KeepFreeRam, DateTime? Original = null, long From = 0) : IEffect;

/// <summary>Cortar ya todo lo que un destino escribe o tiene encadenado.</summary>
internal sealed record StopTarget(TargetId Target) : IEffect;

/// <summary>Parar lo que un destino copia sin perderlo, o que siga: se queda en el mismo byte.</summary>
internal sealed record HoldTarget(TargetId Target, bool Held) : IEffect;

/// <summary>
/// Un destino parado estorba a los demás: suelta lo leído y vuelve a la cola.
/// </summary>
/// <param name="Keep">
/// Sin perder lo escrito: su parcial se queda abierto (<see cref="KeptParts"/>), contesta con <c>WritePaused</c> y sigue desde ahí. Si
/// no, se corta y empezará de nuevo.
/// </param>
/// <param name="Always">Aunque ningún lector lo espere: lo que hace falta es su RAM.</param>
internal sealed record MakeWay(TargetId Target, bool Always, bool Keep) : IEffect;

/// <summary>Quitar un parcial que esperaba (<see cref="KeptParts"/>).</summary>
/// <param name="Report">Contestar con <c>WriteFailed</c> cancelado cuando ya no esté.</param>
internal sealed record DropKept(TransferId Id, bool Report = false) : IEffect;

/// <summary>Avisar cuando en unos destinos parados ya no se esté escribiendo nada. Un disco colgado no lo retiene más que su plazo.</summary>
internal sealed record WhenQuiet(IReadOnlyCollection<TargetId> Targets, Action Reached) : IEffect;

/// <summary>
/// Quien escribía en ese destino se perdió y no va a contestar: lo siguiente no espera por él. Su RAM vuelve si algún día vuelve.
/// </summary>
internal sealed record ForgetTarget(TargetId Target) : IEffect;

/// <summary>Cortar la escritura de una transferencia (cancelada mientras se copiaba).</summary>
internal sealed record StopTransfer(TransferId Id) : IEffect;

/// <summary>A quién se le dice lo que se va leyendo de un fichero. Tras cada trozo: vuelve al momento.</summary>
internal interface IReadWatch
{
    public void Got(int bytes);

    /// <summary>Se espera a los destinos, o ya no.</summary>
    public void Waits(bool waiting);
}

/// <summary>A quién se le dice lo que se va escribiendo. Lo llaman muchos hilos, tras cada trozo: vuelve al momento.</summary>
internal interface IWriteMeter
{
    /// <param name="upTo">Lo escrito de ese fichero en este intento.</param>
    public void Wrote(TargetId target, TransferId transfer, int bytes, long upTo);

    /// <summary>
    /// Se le pide algo al dispositivo de un destino (un trozo, asegurar lo escrito): hasta que se suelta, se espera a que
    /// conteste. Un destino hace una cosa cada vez.
    /// </summary>
    public IDisposable Asks(TargetId target);
}
