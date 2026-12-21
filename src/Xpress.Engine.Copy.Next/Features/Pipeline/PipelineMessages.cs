using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Un destino copia él solo un fichero entero (copia directa de un pequeño, o destino aislado): lee el
/// origen y lo escribe de forma segura, a un parcial verificado y renombrado al final. Contesta con
/// <c>WriteFinished</c> o <c>WriteFailed</c>. Va después de lo que ese destino ya tenga pendiente.
/// </summary>
/// <param name="Root">La raíz del destino: si no existe, no se escribe (el motor nunca la crea).</param>
internal sealed record WriteFile(TransferId Id, TargetId Target, string Root, string Source, string Destination) : IEffect;

/// <summary>Un destino de una lectura compartida: a dónde va lo leído.</summary>
/// <param name="Cap">Lo que su carril puede tener leído y sin escribir en modo acotado (su RAM más la extra).</param>
internal sealed record LaneSpec(TransferId Id, TargetId Target, string Root, string Destination, long Cap);

/// <summary>Cómo usa la RAM una lectura compartida (los valores vigentes al empezarla).</summary>
internal sealed record ReadMemory(MemoryMode Mode, bool LimitRam, long KeepFreeRam);

/// <summary>
/// El lector del volumen lee un fichero una sola vez y reparte cada trozo a todos sus destinos (un
/// carril por destino, que lo escribe en su turno). Al acabar de leer manda <c>SharedReadDone</c>; cada
/// carril contesta por su cuenta con <c>WriteFinished</c> o <c>WriteFailed</c>.
/// </summary>
internal sealed record ReadShared(string Volume, string Source, long Length, IReadOnlyList<LaneSpec> Lanes, ReadMemory Memory) : IEffect;
