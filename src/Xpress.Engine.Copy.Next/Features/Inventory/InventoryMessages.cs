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
