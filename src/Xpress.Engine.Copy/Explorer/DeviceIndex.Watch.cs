namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Vigilar el dispositivo entero, no solo las carpetas abiertas: un borrado o una copia de fuera en una
/// carpeta que nunca se abrió también se nota. Un solo FileSystemWatcher recursivo por destino: no lee
/// nada, solo escucha, así que no compite con la copia. Lo de las carpetas que la memoria conoce va por
/// el camino de siempre (se relee y se compara); un borrado en una que no conoce se avisa por su ruta,
/// que basta para dejar de contar lo entregado allí.
/// </summary>
internal sealed partial class DeviceIndex
{
    private FileSystemWatcher? _deviceWatcher;
    private bool _deviceWatchTried;
    private readonly HashSet<string> _goneUnknown = new(Planner.PathComparer);
    private Task? _goneFlusher;

    /// <summary>Cuánto se juntan los borrados de carpetas desconocidas antes de avisarlos (uno por lote).</summary>
    internal static TimeSpan GoneBatch { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Vigilar el dispositivo entero (<see cref="ExplorerOptions.WatchFolders"/> y <see cref="ExplorerOptions.RecordOutsideDeletes"/>).</summary>
    public bool WatchesDevice { get; set; }

    /// <summary>¿Lo está vigilando el sistema? False si no se pudo (red, sin permiso) o se cayó: entonces se nota al releer.</summary>
    public bool IsWatchingDevice
    {
        get { lock (_sync) return _deviceWatcher is not null; }
    }

    /// <summary>
    /// Borrados de fuera en carpetas que la memoria no conoce, por su ruta dentro del destino (un
    /// fichero o una carpeta entera). Sin tamaño: no se sabe.
    /// </summary>
    public event Action<IReadOnlyList<string>>? DeletedUnknown;

    /// <summary>
    /// El vigilante del dispositivo empieza (o perdió avisos): lo que se borró antes, sin él, no se
    /// avisó. Quien escucha comprueba que lo entregado sigue ahí. Fuera de los candados del índice.
    /// </summary>
    public event Action? DeviceWatchStarted;

    /// <summary>
    /// Empieza a vigilar el dispositivo, una sola vez. Solo una carpeta de este equipo, y nunca en
    /// virtual. En otro hilo: arrancar el watcher toca el disco (en macOS tarda), y quien llama es la
    /// reconexión, que no se puede quedar esperando.
    /// </summary>
    private void StartDeviceWatch()
    {
        lock (_sync)
        {
            if (_deviceWatchTried || !WatchesDevice || _browser is not null || Virtual || _ct.IsCancellationRequested) return;
            _deviceWatchTried = true;
            _deviceWatchStart = Task.Run(OpenDeviceWatch);
        }
    }

    private Task? _deviceWatchStart;

    private void OpenDeviceWatch()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(_root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = 64 * 1024,
            };
            watcher.Created += (_, e) => OnDeviceChange(e.Name, deleted: false);
            watcher.Changed += (_, e) => OnDeviceChange(e.Name, deleted: false);
            watcher.Deleted += (_, e) => OnDeviceChange(e.Name, deleted: true);
            // Renombrar: lo viejo ya no está en su ruta; lo nuevo aparece.
            watcher.Renamed += (_, e) =>
            {
                OnDeviceChange(e.OldName, deleted: true);
                OnDeviceChange(e.Name, deleted: false);
            };
            // Búfer lleno o el dispositivo se va: se perdieron avisos. Se relee lo conocido.
            watcher.Error += (_, _) => Resync();
            watcher.EnableRaisingEvents = true;
            lock (_sync)
            {
                if (_ct.IsCancellationRequested) { watcher.Dispose(); return; }
                _deviceWatcher = watcher;
            }
            DeviceWatchStarted?.Invoke();
        }
        catch (Exception e) when (e is IOException or ArgumentException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            watcher?.Dispose();   // no se puede vigilar: se nota al releer, como antes
        }
    }

    private void StopDeviceWatch()
    {
        FileSystemWatcher? watcher;
        lock (_sync)
        {
            watcher = _deviceWatcher;
            _deviceWatcher = null;
        }
        watcher?.Dispose();
    }

    /// <summary>Un aviso del sistema (ruta dentro del destino). En el hilo del watcher: nunca lanza.</summary>
    private void OnDeviceChange(string? name, bool deleted)
    {
        if (string.IsNullOrEmpty(name) || _ct.IsCancellationRequested) return;
        var rel = name.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        var file = Path.GetFileName(rel);
        // Lo que el engine escribe a medias, la marca y lo oculto nunca cuentan.
        if (file.Length == 0 || file.StartsWith('.') || file.EndsWith(PartFiles.Extension, StringComparison.OrdinalIgnoreCase)
            || Planner.PathComparer.Equals(file, SessionMarker.FileName)) return;
        var parent = ParentOf(rel);
        bool parentKnown, unknownFolder;
        lock (_sync)
        {
            parentKnown = _folders.TryGetValue(parent, out var p);
            // Una carpeta que la memoria nombra pero nunca leyó: al releer su carpeta se ve que se fue,
            // pero no lo que tenía dentro. Eso lo cuenta su ruta.
            unknownFolder = parentKnown && !_folders.ContainsKey(rel)
                && p!.Entries.Any(e => e.IsFolder && Planner.PathComparer.Equals(e.Name, file));
        }
        try
        {
            if (parentKnown) OutsideChange(parent, file);
            if (!deleted || parentKnown && !unknownFolder) return;   // una copia de fuera en una carpeta desconocida no cambia lo entregado
            if (_ownLive(Full(rel))) return;
            // Recién escrito por el engine: si sigue ahí, el aviso es suyo; si no, se borró desde fuera.
            if (RecentlyOwn(rel) && Exists(rel)) return;
            lock (_sync)
            {
                if (Expected(rel)) return;
                _goneUnknown.Add(rel);
                _goneFlusher ??= Task.Run(FlushGoneAsync);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Un aviso que no se puede mirar se pierde; al releer la carpeta se nota.
        }
    }

    /// <summary>Avisa en lotes los borrados de carpetas desconocidas: borrar mil ficheros es un aviso, no mil.</summary>
    private async Task FlushGoneAsync()
    {
        try
        {
            while (!_ct.IsCancellationRequested)
            {
                await Task.Delay(GoneBatch, _ct).ConfigureAwait(false);
                List<string> gone;
                lock (_sync)
                {
                    if (_goneUnknown.Count == 0) { _goneFlusher = null; return; }
                    gone = [.. _goneUnknown];
                    _goneUnknown.Clear();
                }
                DeletedUnknown?.Invoke(gone);
            }
        }
        catch (OperationCanceledException) { /* cierre del engine */ }
    }

    /// <summary>Se perdieron avisos: todo lo conocido se vuelve a leer y comparar.</summary>
    private void Resync()
    {
        List<string> known;
        lock (_sync)
        {
            known = [.. _folders.Keys];
            foreach (var f in _folders.Values) f.Stale = true;
        }
        foreach (var rel in known) Enqueue(rel, Priority.Revalidate);
        DeviceWatchStarted?.Invoke();   // lo de las carpetas que no conoce también pudo borrarse
    }
}
