namespace Xpress.Engine.Copy;

/// <summary>
/// Lo que va hacia un destino: en cola, copiándose o esperando un reintento. Una ruta suya es de una sola copia, y por
/// eso nunca se escriben dos ficheros en el mismo sitio. Lo apunta quien lleva las copias; los demás preguntan.
/// </summary>
internal sealed class TargetWork
{
    private readonly Dictionary<string, TransferId> _byPath = new(Paths.Comparer);

    /// <summary>Las rutas (relativas) hacia las que va algo.</summary>
    public IReadOnlyCollection<string> GoingTo => _byPath.Keys;

    public bool IsEmpty => _byPath.Count == 0;

    /// <summary>Quién va hacia esa ruta.</summary>
    public TransferId? OwnerOf(string relative) => _byPath.TryGetValue(relative, out var owner) ? owner : null;

    /// <summary>Esa ruta es ahora de esta copia (también si se la quita a otra).</summary>
    public void Takes(string relative, TransferId id) => _byPath[relative] = id;

    /// <summary>Esa copia terminó. Si la ruta ya es de otra, sigue siendo suya.</summary>
    public void Leaves(string relative, TransferId id)
    {
        if (OwnerOf(relative) == id)
        {
            _byPath.Remove(relative);
        }
    }
}
