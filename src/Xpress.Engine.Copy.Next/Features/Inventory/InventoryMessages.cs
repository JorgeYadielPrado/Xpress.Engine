using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Inventory;

/// <summary>Lo que la sesión dejó en un destino: ficheros y bytes entregados (o que ya estaban).</summary>
internal sealed record InventoryTotals(int Files, long Bytes);

/// <summary>Pregunta por lo que hay en un destino.</summary>
internal sealed record GetInventory(TargetId Target) : IRequest<InventoryTotals>;

/// <summary>Las rutas (relativas al destino) que la sesión dejó en él, en orden.</summary>
internal sealed record GetDelivered(TargetId Target) : IRequest<IReadOnlyList<string>>;

/// <summary>Lo que la sesión dejó en un destino, con el origen del que salió cada fichero.</summary>
internal sealed record GetSources(TargetId Target) : IRequest<IReadOnlyList<(string Relative, string Source)>>;

/// <summary>Un fichero llegó entero a un destino, copiado por una tirada.</summary>
/// <param name="IsRecopy">Esa ruta ya se había copiado en la sesión (lo borraron o cambió): no es una entrega nueva.</param>
internal sealed record FileDelivered(TransferInfo Transfer, string Relative, bool IsRecopy) : IFact;

/// <summary>Un fichero que la sesión dejó en un destino. <paramref name="Version"/> cambia si vuelve a entregarse.</summary>
internal readonly record struct Present(string Relative, long Version);

/// <summary>Lo que la sesión dejó en esas rutas de un destino o dentro de ellas (null: en todo él), para mirarlo en el disco.</summary>
internal sealed record GetPresent(TargetId Target, IReadOnlyList<string>? Items) : IRequest<IReadOnlyList<Present>>;

/// <summary>
/// Se miró el disco: esto ya no está y esto está en otra ruta. Lo que se volvió a entregar mientras se miraba no
/// se toca. Contesta lo que queda.
/// </summary>
internal sealed record ReportDisk(TargetId Target, IReadOnlyList<Present> Gone, IReadOnlyList<(Present What, string To)> Moved) : IRequest<InventoryTotals>;

/// <summary>Quien usa el motor dice que esas rutas de un destino (o lo de dentro) ya no están. Contesta cuántas había.</summary>
internal sealed record ForgetDelivered(TargetId Target, IReadOnlyList<string> Items) : IRequest<int>;

/// <summary>
/// De lo que la sesión dejó en un destino, esto ya no está y esto está en otra ruta, lo hiciera quien lo hiciera.
/// Es el único aviso de eso: quien lleve algo de lo entregado escucha este, y no a quien borra.
/// </summary>
/// <param name="Outside">Lo hizo otro, no una tirada.</param>
internal sealed record DeliveredChanged(TargetId Target, IReadOnlyList<SyncFile> Gone, IReadOnlyList<SyncMove> Moved, bool Outside) : IFact;
