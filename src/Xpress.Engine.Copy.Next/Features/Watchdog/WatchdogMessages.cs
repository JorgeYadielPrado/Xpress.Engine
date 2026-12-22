using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Watchdog;

/// <summary>Le toca mirar si algo se quedó parado (lo entrega el temporizador central).</summary>
internal sealed record LookAround : ICommand;

/// <summary>Cada feature apunta en <paramref name="Stock"/> lo que tiene abierto, y por qué espera lo que espera.</summary>
internal sealed record TakingStock(Stock Stock) : IFact;

/// <summary>Ya apuntaron todas.</summary>
internal sealed record StockTaken(Stock Stock) : IFact;

/// <summary>
/// Estos ficheros están atascados: tendrían que moverse, y nada los mueve.
/// </summary>
/// <param name="Lost">
/// Quien los copiaba no contesta ni cuando se le corta (o nadie los tiene): se dan por sueltos y vuelven a la cola. Si no,
/// primero se cortan, y vuelven cuando contesten.
/// </param>
internal sealed record StuckFound(TargetId Target, IReadOnlyList<TransferId> Transfers, bool Lost) : IFact;

/// <summary>Lo que hay abierto en un momento.</summary>
internal sealed class Stock
{
    private readonly HashSet<TransferId> _explained = [];

    public List<StockItem> Open { get; } = [];

    /// <summary>Lo escrito en cada destino, y si es normal que no avance (parado, o se espera a que conteste).</summary>
    public Dictionary<TargetId, (long Written, bool MayRest)> Targets { get; } = [];

    /// <summary>Hay una razón para que esa espere: su destino en pausa, su origen que no está, su turno…</summary>
    public void Waits(TransferId id) => _explained.Add(id);

    public bool HasReason(TransferId id) => _explained.Contains(id);
}

/// <summary>Una transferencia abierta.</summary>
internal readonly record struct StockItem(TransferId Id, TargetId Target, bool Running);
