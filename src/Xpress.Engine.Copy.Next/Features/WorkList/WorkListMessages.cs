using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.WorkList;

/// <summary>La lista de trabajo de un destino, en su orden.</summary>
internal sealed record GetWork(TargetId Target) : IRequest<IReadOnlyList<WorkItem>>;

/// <summary>La lista de trabajo de una carpeta de un destino («» es su raíz), resumida: para enseñarla sin traer miles de filas.</summary>
internal sealed record GetFolderWork(TargetId Target, string Folder) : IRequest<FolderWork>;

/// <summary>Cuántos ficheros tiene la lista de un destino, sin armarla.</summary>
internal sealed record CountWork(TargetId Target) : IRequest<int>;

/// <summary>
/// Pide copiar primero un fichero que espera: pasa delante de lo que espera (detrás de lo pedido antes).
/// Contesta si se pudo (no si ya se copia o terminó).
/// </summary>
internal sealed record CopyFirst(TargetId Target, TransferId Id) : IRequest<bool>;

/// <summary>
/// El usuario pone unos ficheros que esperan en otro sitio de la lista: delante de <paramref name="Before"/> o, sin él, al final. Solo en un
/// destino aislado: en uno compartido elige el lector. Contesta si se movió algo.
/// </summary>
internal sealed record MoveInWork(TargetId Target, IReadOnlyList<TransferId> Ids, TransferId? Before) : IRequest<bool>;

/// <summary>El usuario ordenó lo que espera en un destino aislado: este es su orden, entero.</summary>
internal sealed record WorkReordered(TargetId Target, IReadOnlyList<TransferId> Order) : IFact;

/// <summary>
/// Quita ficheros de la lista: lo que espera o se copia se cancela; lo fallido se olvida. Lo que ya está
/// en el destino no se quita así. Contesta cuántos quitó.
/// </summary>
internal sealed record RemoveFromWork(TargetId Target, IReadOnlyList<TransferId> Ids) : IRequest<int>;

/// <summary>Se pidió copiar primero esta transferencia; <paramref name="Order"/> dice en qué orden se pidió.</summary>
internal sealed record MovedFirst(TransferId Id, long Order) : IFact;

/// <summary>Se quitaron de la lista transferencias que aún esperaban o se copiaban: hay que cancelarlas.</summary>
internal sealed record WorkRemoved(IReadOnlyList<TransferId> Ids) : IFact;
