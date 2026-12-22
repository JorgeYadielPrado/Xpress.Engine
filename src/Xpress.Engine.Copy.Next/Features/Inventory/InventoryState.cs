namespace Xpress.Engine.Copy.Next.Features.Inventory;

/// <summary>
/// Lo que hay en un destino según la sesión: ruta relativa → bytes y de qué origen salió. Los totales son la definición del
/// mapa, no sumas y restas repartidas: una ruta nunca cuenta dos veces.
/// </summary>
internal sealed class TargetInventory
{
    private readonly Dictionary<string, (long Length, string Source, DateTime? LastWriteUtc)> _delivered = new(Paths.Comparer);

    public long Bytes { get; private set; }

    public int Files => _delivered.Count;

    public IReadOnlyList<string> Delivered() => [.. _delivered.Keys.Order(Paths.Comparer)];

    /// <summary>Lo entregado, con el origen del que salió.</summary>
    public IEnumerable<(string Relative, string Source)> Sources() => _delivered.Select(d => (d.Key, d.Value.Source));

    public IReadOnlyList<SavedFile> ToSave() => [.. _delivered.Select(d => new SavedFile(d.Value.Source, d.Key, d.Value.Length, d.Value.LastWriteUtc))];

    /// <summary>Ya no está en el destino: deja de contar.</summary>
    public void Forget(string relative)
    {
        if (_delivered.Remove(relative, out var gone)) Bytes -= gone.Length;
    }

    /// <summary>Está en otra ruta del destino: sigue contando, una vez.</summary>
    public void Move(string from, string to)
    {
        if (!_delivered.TryGetValue(from, out var file)) return;
        Forget(from);
        Deliver(to, file.Length, file.Source, file.LastWriteUtc);
    }

    /// <summary>La ruta está en el destino con este tamaño. Devuelve si ya estaba (una recopia).</summary>
    public bool Deliver(string relative, long length, string source, DateTime? lastWriteUtc = null)
    {
        var again = _delivered.Remove(relative, out var before);
        if (again) Bytes -= before.Length;
        _delivered[relative] = (length, source, lastWriteUtc);
        Bytes += length;
        return again;
    }
}
