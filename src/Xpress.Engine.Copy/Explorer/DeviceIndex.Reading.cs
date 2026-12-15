namespace Xpress.Engine.Copy.Internal;

/// <summary>Leer lo que hay: de la memoria si está fresca, o del disco, con tamaños por carpeta.</summary>
internal sealed partial class DeviceIndex
{
    /// <summary>
    /// Lo que hay en la carpeta: de la memoria si está y sigue valiendo (y entonces se relee detrás
    /// si hace rato que se leyó), o del disco ahora. Además precarga sus subcarpetas.
    /// </summary>
    /// <exception cref="DirectoryNotFoundException">La carpeta no existe.</exception>
    public List<DiskEntry> Get(string rel, out bool fromCache)
    {
        List<DiskEntry>? cached = null;
        var revalidate = false;
        lock (_sync)
        {
            if (_folders.TryGetValue(rel, out var f) && !f.Stale)
            {
                cached = f.Entries;
                revalidate = !Virtual && _clock.UtcNow - f.ReadUtc > Fresh;
            }
        }
        fromCache = cached is not null;
        var entries = cached ?? Read(rel);
        if (revalidate) Enqueue(rel, Priority.Revalidate);
        // La profundidad se cuenta desde la carpeta que se está mirando, no desde la raíz: con
        // «dos niveles», entrar en una carpeta indexa esa carpeta y un nivel más, en cualquier
        // profundidad. Así la memoria del explorador sigue a la navegación.
        var baseDepth = DepthOf(rel);
        foreach (var sub in entries.Where(e => e.IsFolder))
        {
            var child = Path.Combine(rel, sub.Name);
            if (DepthOf(child) - baseDepth > _maxDepth) continue;
            bool known;
            lock (_sync) known = _folders.ContainsKey(child);
            if (!known) Enqueue(child, Priority.Prefetch);
        }
        if (_maxDepth > 0) StartCrawl();
        return entries;
    }

    /// <summary>
    /// Para el explorador de un celular: lo que se sabe de esa carpeta, sin tocar el teléfono. Null si no
    /// se conoce o la propia app la dejó en duda: entonces se lee esa carpeta, y solo esa.
    /// </summary>
    public List<DiskEntry>? Known(string rel)
    {
        lock (_sync) return _folders.TryGetValue(rel, out var f) && !f.Stale ? f.Entries : null;
    }

    /// <summary>
    /// Lo que la memoria sabe de esa ruta, sin tocar el dispositivo: true (con su entrada) si está, false
    /// si su carpeta se conoce y no está, null si no se sabe. La raíz siempre está (sin entrada).
    /// </summary>
    public bool? Remembers(string rel, out DiskEntry? entry)
    {
        entry = null;
        if (rel.Length == 0) return true;
        var parent = Path.GetDirectoryName(rel) ?? "";
        var name = Path.GetFileName(rel);
        lock (_sync)
        {
            if (!_folders.TryGetValue(parent, out var f) || f.Stale) return null;
            entry = f.Entries.FirstOrDefault(e => Planner.PathComparer.Equals(e.Name, name));
            return entry is not null;
        }
    }

    /// <summary>
    /// Todo lo que la memoria conoce bajo esa carpeta (sin tocar el dispositivo), con su ruta relativa:
    /// para buscar con el explorador virtual. Lo que no se conoce no sale.
    /// </summary>
    public List<(string Rel, DiskEntry Entry)> Walk(string rel)
    {
        // Cada carpeta que se conoce bajo esa (aunque no se conozca la de en medio), copiada bajo el candado.
        var prefix = rel.Length == 0 ? "" : rel + Path.DirectorySeparatorChar;
        var found = new List<(string, DiskEntry)>();
        lock (_sync)
            foreach (var (folder, f) in _folders)
            {
                if (f.Stale) continue;
                if (rel.Length > 0 && !Planner.PathComparer.Equals(folder, rel) && !folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var e in f.Entries) found.Add((Path.Combine(folder, e.Name), e));
            }
        return found;
    }

    /// <summary>Lo que el explorador acaba de leer de un celular en la carpeta donde está: se recuerda tal cual.</summary>
    public void Learned(string rel, List<DiskEntry> entries)
    {
        bool changed;
        lock (_sync)
        {
            changed = !_folders.TryGetValue(rel, out var old) || !Same(old.Entries, entries);
            _folders[rel] = new Folder { Entries = entries, ReadUtc = _clock.UtcNow };
            TrimLocked();
        }
        if (changed) Changed(rel);
    }

    /// <summary>Elementos y tamaño de una carpeta, si se sabe (tamaño: solo si todo lo de dentro está leído).</summary>
    public (int? Items, long? Size) Info(string rel, Dictionary<string, long?> memo)
    {
        lock (_sync)
        {
            if (!_folders.TryGetValue(rel, out var f)) return (null, null);
            return (f.Entries.Count(e => !e.Name.EndsWith(PartFiles.Extension, StringComparison.OrdinalIgnoreCase)), SizeOf(rel, memo, 0));
        }
    }

    /// <summary>Bajo el candado. Null si falta alguna carpeta de dentro por leer.</summary>
    private long? SizeOf(string rel, Dictionary<string, long?> memo, int depth)
    {
        if (memo.TryGetValue(rel, out var known)) return known;
        long? size = null;
        if (depth < 64 && _folders.TryGetValue(rel, out var f))
        {
            long total = 0;
            var complete = true;
            foreach (var e in f.Entries)
            {
                if (!e.IsFolder) { total += e.Length; continue; }
                if (SizeOf(Path.Combine(rel, e.Name), memo, depth + 1) is { } s) total += s;
                else { complete = false; break; }
            }
            size = complete ? total : null;
        }
        memo[rel] = size;
        return size;
    }

    /// <summary>Lee la carpeta del disco y la guarda. Avisa si cambió respecto a lo que se sabía.</summary>
    private List<DiskEntry> Read(string rel)
    {
        Interlocked.Increment(ref _diskReads);
        var listed = List(rel);
        if (listed is null)
        {
            // Con el dispositivo fuera no falta nada: solo no se ve.
            List<(string, long)> lost = [];
            if (Present()) lock (_sync) if (!Expected(rel)) FilesUnder(rel, lost);
            Forget(rel);
            Report(lost);
            throw _texts.Error(m => new DirectoryNotFoundException(m), MessageCode.FolderGone);
        }
        var entries = listed;
        // Fuera del candado: preguntar si está es E/S (y en un celular, esperar su turno).
        var present = !Virtual && Present();
        bool changed;
        List<(string, long)> gone = [];
        lock (_sync)
        {
            changed = !_folders.TryGetValue(rel, out var old) || !Same(old.Entries, entries);
            // Una carpeta que llegó desde fuera: todo lo suyo es nuevo.
            var before = old?.Entries ?? (_fresh.Remove(rel) ? [] : null);
            // Un celular no busca cambios de fuera: lo que cambia lo sabe la app porque lo hace ella.
            if (present && before is not null && changed) Compare(rel, before, entries, gone);
            _folders[rel] = new Folder { Entries = entries, ReadUtc = _clock.UtcNow };
            TrimLocked();
        }
        Report(gone);
        List<string> next;
        lock (_sync) { next = [.. _toRead]; _toRead.Clear(); }
        foreach (var path in next) Enqueue(path, Priority.Revalidate);
        foreach (var sub in entries.Where(e => e.IsFolder))
        {
            var child = Path.Combine(rel, sub.Name);
            if (DepthOf(child) <= _maxDepth && !Skipped(child)) Enqueue(child, Priority.Crawl);
        }
        if (changed) Changed(rel);
        return entries;
    }

    /// <summary>Profundidad de una carpeta dentro del destino: la raíz es 0.</summary>
    private static int DepthOf(string rel)
    {
        if (rel.Length == 0) return 0;
        var depth = 1;
        foreach (var c in rel)
            if (c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar) depth++;
        return depth;
    }

    /// <summary>Bajo el candado: si hay más carpetas que el tope, se olvidan las leídas hace más tiempo.</summary>
    private void TrimLocked()
    {
        while (_folders.Count > _maxFolders)
        {
            string? oldest = null;
            var at = DateTime.MaxValue;
            foreach (var (key, value) in _folders)
            {
                if (key.Length == 0 || value.ReadUtc >= at) continue;   // la raíz nunca se olvida
                at = value.ReadUtc;
                oldest = key;
            }
            if (oldest is null) break;
            _folders.Remove(oldest);
        }
    }

    /// <summary>Lo que hay en una carpeta del disco, sin subcarpetas: lo que se ve (sin ocultos ni la marca de sesión).</summary>
    public static List<DiskEntry> ReadDisk(string full)
    {
        var entries = new List<DiskEntry>();
        foreach (var dir in new DirectoryInfo(full).EnumerateDirectories("*", Enumeration))
            entries.Add(new DiskEntry(dir.Name, true, 0, dir.LastWriteTimeUtc));
        foreach (var file in new DirectoryInfo(full).EnumerateFiles("*", Enumeration))
        {
            if (Planner.PathComparer.Equals(file.Name, SessionMarker.FileName)) continue;
            try { entries.Add(new DiskEntry(file.Name, false, file.Length, file.LastWriteTimeUtc)); }
            catch (IOException) { /* desapareció mientras se leía */ }
        }
        return entries;
    }

    private bool Present() => _connected() && (_browser is not null || Directory.Exists(_root));

    /// <summary>La ruta del driver (con <c>/</c>) de una ruta dentro del destino.</summary>
    private static string DriverRel(string rel) => rel.Replace(Path.DirectorySeparatorChar, '/');

    /// <summary>
    /// Lo que hay en la carpeta, sin subcarpetas: del disco o, en un celular, de su driver. Null si la
    /// carpeta no existe. Un celular ocupado contesta con lo último que vio: eso no vale para el índice
    /// (podría dar por borrado lo recién copiado), así que se deja para luego.
    /// </summary>
    private List<DiskEntry>? List(string rel)
    {
        if (_browser is null)
        {
            var full = Full(rel);
            return Directory.Exists(full) ? ReadDisk(full) : null;
        }
        // El índice nunca es prioridad: si el dispositivo está ocupado o alguien lo espera, ahora no.
        var listing = _browser.BrowseIfIdle(DriverRel(rel));
        if (listing is null || listing.FromCache) throw new IndexBusyException();
        return listing.Entries?
            .Where(e => !e.Hidden && !Planner.PathComparer.Equals(Name(e.Path), SessionMarker.FileName))
            .Select(e => new DiskEntry(Name(e.Path), e.IsFolder, e.Length, e.LastWriteUtc))
            .ToList();
        static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];
    }

    /// <summary>El dispositivo (un celular) está ocupado o alguien lo espera: la carpeta se lee luego.</summary>
    private sealed class IndexBusyException : IOException;

    /// <summary>Esa entrada (fichero o carpeta), del disco o del driver; null si no está.</summary>
    private DiskEntry? EntryAt(string rel)
    {
        var name = Path.GetFileName(rel);
        if (_browser is not null)
            return _browser.Entry(DriverRel(rel)) is { } e ? new DiskEntry(name, e.IsFolder, e.Length, e.LastWriteUtc) : null;
        var full = Full(rel);
        if (Directory.Exists(full)) return new DiskEntry(name, true, 0, Directory.GetLastWriteTimeUtc(full));
        var info = new FileInfo(full);
        return info.Exists ? new DiskEntry(name, false, info.Length, info.LastWriteTimeUtc) : null;
    }

    private void Report(List<(string, long)> gone)
    {
        if (gone.Count > 0) DeletedOutside?.Invoke(gone);
    }
}
