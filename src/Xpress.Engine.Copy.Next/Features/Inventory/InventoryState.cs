namespace Xpress.Engine.Copy.Next.Features.Inventory;

/// <summary>
/// Lo que hay en un destino según la sesión: ruta relativa → bytes. Los totales son la definición del
/// mapa, no sumas y restas repartidas: una ruta nunca cuenta dos veces.
/// </summary>
internal sealed class TargetInventory
{
    private readonly Dictionary<string, long> _delivered = new(Paths.Comparer);

    public long Bytes { get; private set; }

    public int Files => _delivered.Count;

    public IReadOnlyList<string> Delivered() => [.. _delivered.Keys.Order(Paths.Comparer)];

    /// <summary>La ruta está en el destino con este tamaño. Devuelve si ya estaba (una recopia).</summary>
    public bool Deliver(string relative, long length)
    {
        var again = _delivered.Remove(relative, out var before);
        if (again) Bytes -= before;
        _delivered[relative] = length;
        Bytes += length;
        return again;
    }
}
