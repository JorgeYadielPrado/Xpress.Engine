using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>
/// Lo que se sabe de un aparato sin volver a mirarlo: cada carpeta leída, puesta al día con lo que hace la app. No sabe lo que hacen otros.
/// Pasado el tope se olvida lo que lleva más tiempo sin leerse, nunca la raíz.
/// </summary>
internal sealed class FolderMemory(string root, int maxFolders)
{
    private sealed class Folder(IReadOnlyList<Item> items)
    {
        private Dictionary<string, Item>? _byName;   // se prepara la primera vez que hace falta: la mayoría de las carpetas solo se leen
        private (long Files, List<string> Folders)? _inside;

        public LinkedListNode<string>? Age { get; init; }

        public IReadOnlyCollection<Item> Items => _byName is null ? items : _byName.Values;

        /// <summary>Lo que ocupan sus ficheros y qué carpetas tiene (sin los enlaces). Guardado: se pregunta en cada vistazo.</summary>
        public (long Files, List<string> Folders) Inside =>
            _inside ??= (Items.Where(i => !i.IsFolder).Sum(i => i.Length), [.. Items.Where(i => i is { IsFolder: true, IsLink: false }).Select(i => i.Path)]);

        public Item? Find(string path) => ByName().TryGetValue(FilePath.Name(path), out var item) ? item : null;

        public void Put(Item item)
        {
            ByName()[FilePath.Name(item.Path)] = item;
            _inside = null;
        }

        public void Remove(string path)
        {
            if (ByName().Remove(FilePath.Name(path)))
            {
                _inside = null;
            }
        }

        private Dictionary<string, Item> ByName()
        {
            if (_byName is not null)
            {
                return _byName;
            }

            _byName = new Dictionary<string, Item>(items.Count, Paths.Comparer);
            foreach (var item in items)
            {
                _byName[FilePath.Name(item.Path)] = item;
            }

            return _byName;
        }
    }

    /// <summary>Una lectura en marcha. Si la app cambia esa carpeta mientras, lo leído puede ser ya viejo y no se guarda.</summary>
    internal sealed class Reading(string folder)
    {
        public string Folder => folder;
        public bool IsOld { get; set; }

        /// <summary>Carpetas suyas que se sabe que están y que lo leído puede no traer: llegaron mientras.</summary>
        public HashSet<string> Newer { get; } = new(Paths.Comparer);
    }

    private readonly Lock _sync = new();
    private readonly Dictionary<string, Folder> _folders = new(Paths.Comparer);
    private readonly LinkedList<string> _oldest = new();
    private readonly List<Reading> _reading = [];
    private bool _forgotSome;

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _folders.Count;
            }
        }
    }

    public bool Knows(string folder)
    {
        lock (_sync)
        {
            return _folders.ContainsKey(folder);
        }
    }

    /// <summary>Lo que tiene una carpeta. Null si no se sabe.</summary>
    public IReadOnlyList<Item>? Find(string folder)
    {
        lock (_sync)
        {
            return _folders.TryGetValue(folder, out var known) ? [.. known.Items] : null;
        }
    }

    /// <summary>Lo que hay en una ruta: contesta si se sabe, y null si se sabe que no hay nada.</summary>
    public bool TryLook(string path, out Item? item)
    {
        item = null;
        lock (_sync)
        {
            if (FilePath.Parent(path) is not { } parent || !_folders.TryGetValue(parent, out var folder))
            {
                return false;
            }

            item = folder.Find(path);
            return true;
        }
    }

    /// <summary>Los ficheros que se sabe que hay en una ruta: él mismo, o los de dentro si es una carpeta.</summary>
    public List<Item> FilesAt(string path)
    {
        List<Item> files = [];
        if (!TryLook(path, out var item) || item is not { } known)
        {
            return files;
        }

        if (!known.IsFolder)
        {
            return [known];
        }

        var open = new Stack<string>([path]);
        while (open.TryPop(out var folder))
        {
            foreach (var inside in Find(folder) ?? [])
            {
                if (!inside.IsFolder)
                {
                    files.Add(inside);
                }
                else if (!inside.IsLink)
                {
                    open.Push(inside.Path);
                }
            }
        }

        return files;
    }

    /// <summary>
    /// Cuántas cosas tiene una carpeta y cuánto ocupa con todo lo de dentro. El tamaño solo se sabe si se conocen todas las suyas.
    /// </summary>
    public (int? Items, long? Size) SizeOf(string folder)
    {
        lock (_sync)
        {
            return _folders.TryGetValue(folder, out var known) ? (known.Items.Count, Sum(known)) : (null, null);
        }
    }

    private long? Sum(Folder folder)
    {
        var (total, folders) = folder.Inside;
        foreach (var path in folders)
        {
            if (!_folders.TryGetValue(path, out var inside) || Sum(inside) is not { } size)
            {
                return null;
            }

            total += size;
        }
        return total;
    }

    public Reading Begin(string folder)
    {
        var reading = new Reading(folder);
        lock (_sync)
        {
            _reading.Add(reading);
        }

        return reading;
    }

    /// <param name="items">Lo leído. Null si la carpeta no está.</param>
    /// <returns>Las que han ganado una carpeta que no traían: las de más arriba, o ella misma.</returns>
    public IReadOnlyList<string> End(Reading reading, IReadOnlyList<Item>? items)
    {
        lock (_sync)
        {
            _reading.Remove(reading);
            if (items is null)
            {
                Drop(reading.Folder);
            }
            else if (!reading.IsOld)
            {
                Keep(reading.Folder, items);
                return [.. reading.Newer.SelectMany(Exists).Concat(Exists(reading.Folder)).Distinct(Paths.Comparer)];
            }

            return [];
        }
    }

    /// <summary>No se pudo leer: se queda lo que se sabía.</summary>
    public void Abandon(Reading reading)
    {
        lock (_sync)
        {
            _reading.Remove(reading);
        }
    }

    /// <summary>Está ahí, y también las carpetas que lo llevan: la que se conocía sin ellas las gana. Contesta las que han ganado una.</summary>
    public IReadOnlyList<string> Put(Item item)
    {
        lock (_sync)
        {
            if (FilePath.Parent(item.Path) is not { } parent || !FilePath.IsIn(root, parent))
            {
                return [];
            }

            Touch(parent);
            _folders.GetValueOrDefault(parent)?.Put(item);
            return Exists(parent);
        }
    }

    /// <summary>
    /// Esa carpeta está ahí: se apunta en las de más arriba que no la tuvieran, hasta una que ya. Que se conozca por dentro no quiere decir que se
    /// sepa de ella fuera: puede que la mirara alguien recién creada por una copia.
    /// </summary>
    private List<string> Exists(string folder)
    {
        List<string> grown = [];
        for (var path = folder; !Paths.Comparer.Equals(path, root) && FilePath.Parent(path) is { } parent && FilePath.IsIn(root, parent); path = parent)
        {
            foreach (var reading in _reading.Where(r => Paths.Comparer.Equals(r.Folder, parent)))
            {
                reading.Newer.Add(path);
            }

            if (!_folders.TryGetValue(parent, out var above))
            {
                continue;
            }

            if (above.Find(path) is not null)
            {
                break;
            }

            above.Put(Item.NewFolder(path));
            grown.Add(parent);
        }

        return grown;
    }

    /// <summary>Ya no está, ni lo de dentro.</summary>
    public void Remove(string path)
    {
        lock (_sync)
        {
            if (FilePath.Parent(path) is { } parent)
            {
                Touch(parent);
                if (_folders.TryGetValue(parent, out var folder))
                {
                    folder.Remove(path);
                }
            }
            foreach (var reading in _reading.Where(r => FilePath.IsIn(path, r.Folder)))
            {
                reading.IsOld = true;   // se leía cuando aún estaba
            }

            Drop(path);
        }
    }

    /// <summary>De esa carpeta ya no se sabe nada, ni de lo de dentro: se vuelve a leer. Contesta las que se conocían.</summary>
    public IReadOnlyList<string> Forget(string folder)
    {
        lock (_sync)
        {
            foreach (var reading in _reading.Where(r => FilePath.IsIn(folder, r.Folder)))
            {
                reading.IsOld = true;
            }

            // Puede no conocerse ella, o faltar una de en medio, y quedar las de dentro: hay que mirarlas todas.
            List<string> dropped = [.. _folders.Keys.Where(f => FilePath.IsIn(folder, f))];
            dropped.ForEach(f => DropOne(f));
            return dropped;
        }
    }

    private void Touch(string folder)
    {
        foreach (var reading in _reading)
        {
            if (Paths.Comparer.Equals(reading.Folder, folder))
            {
                reading.IsOld = true;
            }
        }
    }

    private void Keep(string path, IReadOnlyList<Item> items)
    {
        // Los parciales van y vienen con cada fichero: recordar uno sería enseñar algo que ya no está.
        if (items.Any(IsPartial))
        {
            items = [.. items.Where(i => !IsPartial(i))];
        }

        if (_folders.Remove(path, out var before) && before.Age is { } age)
        {
            _oldest.Remove(age);
        }

        _folders[path] = new Folder(items) { Age = Paths.Comparer.Equals(path, root) ? null : _oldest.AddLast(path) };
        while (_folders.Count > maxFolders && _oldest.First is { } old)
        {
            _oldest.RemoveFirst();
            _folders.Remove(old.Value);
            _forgotSome = true;
        }
    }

    private static bool IsPartial(Item item) => !item.IsFolder && PartNames.IsPart(item.Path);

    private void Drop(string path)
    {
        if (_forgotSome)
        {
            // Puede faltar una de en medio y quedar las de dentro: hay que mirarlas todas.
            foreach (var inside in _folders.Keys.Where(f => FilePath.IsIn(path, f)).ToList())
            {
                DropOne(inside);
            }

            return;
        }

        var open = new Stack<string>([path]);
        while (open.TryPop(out var next))
        {
            foreach (var inside in DropOne(next)?.Inside.Folders ?? [])
            {
                open.Push(inside);
            }
        }
    }

    private Folder? DropOne(string path)
    {
        if (!_folders.Remove(path, out var folder))
        {
            return null;
        }

        if (folder.Age is { } age)
        {
            _oldest.Remove(age);
        }

        return folder;
    }
}
