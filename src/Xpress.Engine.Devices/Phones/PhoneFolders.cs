namespace Xpress.Engine.Devices.Phones;

/// <summary>
/// Lo que se recuerda de las carpetas de un teléfono, para no volver a preguntárselo: el id de cada una, lo que hay dentro y lo último que se
/// vio. Los ids solo valen con la conexión abierta (<see cref="ForgetIds"/>) y solo los toca quien tiene cogido el teléfono; lo visto se
/// queda, y se puede mirar en cualquier momento.
/// </summary>
internal sealed class PhoneFolders
{
    private readonly Dictionary<string, string> _ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, MtpEntry>> _listings = new(StringComparer.Ordinal);

    // La ruta («almacenamiento/ruta») de cada carpeta cuyo id se conoce.
    private readonly Dictionary<string, string> _pathOf = new(StringComparer.Ordinal);

    // Con su candado: lo enseña el explorador mientras el teléfono está ocupado.
    private readonly Dictionary<string, Seen> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _sync = new();

    /// <summary>Lo que se vio en una carpeta y cuándo.</summary>
    internal sealed record Seen(IReadOnlyList<MtpEntry> Entries, DateTime AtUtc);

    /// <summary>Lo último que se vio en esa carpeta (ruta con «/», «» la raíz), o null si nunca se miró.</summary>
    public Seen? SeenAt(string storageId, string path)
    {
        lock (_sync)
        {
            return _seen.GetValueOrDefault(Key(storageId, path));
        }
    }

    public string? IdOf(string storageId, string path) => _ids.GetValueOrDefault(Key(storageId, path));

    /// <summary>Esa carpeta tiene ese id. La raíz es el propio almacenamiento: solo se apunta su ruta.</summary>
    public void Knows(string storageId, string path, string id)
    {
        _pathOf[id] = Key(storageId, path);
        if (path.Length > 0)
        {
            _ids[Key(storageId, path)] = id;
        }
    }

    /// <summary>Lo que hay en esa carpeta, por nombre, si ya se miró.</summary>
    public Dictionary<string, MtpEntry>? Listing(string folderId) => _listings.GetValueOrDefault(folderId);

    /// <summary>Se miró esa carpeta.</summary>
    public Dictionary<string, MtpEntry> Listed(string folderId, IEnumerable<MtpEntry> entries)
    {
        var byName = new Dictionary<string, MtpEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            byName.TryAdd(entry.Name, entry);
        }

        _listings[folderId] = byName;
        Saw(folderId, byName);
        return byName;
    }

    /// <summary>
    /// Se creó <paramref name="entry"/> en esa carpeta: se apunta en lo ya visto, sin volver a leer
    /// la carpeta entera del teléfono (con miles de fotos, eso tarda).
    /// </summary>
    public void Added(string parentId, MtpEntry entry)
    {
        if (_listings.TryGetValue(parentId, out var known))
        {
            known[entry.Name] = entry;
            Saw(parentId, known);
        }

        if (entry.IsFolder && _pathOf.TryGetValue(parentId, out var key))
        {
            var path = (key.EndsWith('/') ? key : key + "/") + entry.Name;   // la raíz es «almacenamiento/»
            _ids[path] = entry.Id;
            _pathOf[entry.Id] = path;
            _listings.TryAdd(entry.Id, new(StringComparer.OrdinalIgnoreCase));   // recién creada: vacía
        }
    }

    /// <summary>La carpeta ya cambió (se subió, borró o renombró algo): se volverá a mirar.</summary>
    public void Forget(string folderId) => _listings.Remove(folderId);

    /// <summary>Una carpeta se renombró o se borró: se olvidan su id, los de dentro y lo que se vio en ellas.</summary>
    public void ForgetTree(string storageId, string path)
    {
        var key = Key(storageId, path);
        bool Under(string k) => k.Equals(key, StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "/", StringComparison.OrdinalIgnoreCase);
        foreach (var k in _ids.Keys.Where(Under).ToList())
        {
            _ids.Remove(k, out var id);
            _listings.Remove(id!);
            _pathOf.Remove(id!);
        }

        lock (_sync)
        {
            foreach (var k in _seen.Keys.Where(Under).ToList())
            {
                _seen.Remove(k);
            }
        }
    }

    /// <summary>Se cerró la conexión: los ids ya no valen. Lo visto se queda.</summary>
    public void ForgetIds()
    {
        _ids.Clear();
        _listings.Clear();
        _pathOf.Clear();
    }

    private void Saw(string folderId, Dictionary<string, MtpEntry> entries)
    {
        if (_pathOf.TryGetValue(folderId, out var key))
        {
            lock (_sync)
            {
                _seen[key] = new Seen([.. entries.Values], DateTime.UtcNow);
            }
        }
    }

    private static string Key(string storageId, string path) => storageId + "/" + path;
}
