namespace Xpress.Engine.Observer;

/// <summary>Una carpeta que se observa, hasta que se cierra. Solo escucha al sistema: no lee ni recorre nada.</summary>
internal sealed class Observation : IDisposable
{
    private const int _buffer = 64 * 1024;   // el mayor que admite un recurso de red en Windows

    private readonly Action<Change> _tell;
    private readonly Func<string, bool> _ignores;
    private readonly Lock _sync = new();
    private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FileSystemWatcher? _watcher;
    private bool _closed;

    internal Observation(string folder, bool deep, Func<string, bool> ignores, Action<Change> tell)
    {
        (Folder, IsDeep, _ignores, _tell) = (folder, deep, ignores, tell);
        _ = Task.Run(Start);   // empezar toca el disco, y uno colgado no contesta: quien lo pide no espera
    }

    public string Folder { get; }

    /// <summary>También lo de dentro de sus carpetas.</summary>
    public bool IsDeep { get; }

    /// <summary>Contesta cuando ya se escucha: lo que pase desde entonces se cuenta. False si ahí no se puede (un recurso de red, sin permiso, no existe).</summary>
    public Task<bool> Started => _started.Task;

    /// <summary>Se está escuchando. Deja de estarlo si el dispositivo se va.</summary>
    public bool IsListening
    {
        get
        {
            lock (_sync)
            {
                return _watcher is not null;
            }
        }
    }

    /// <summary>Ahí no se pudo escuchar nunca: insistir no sirve hasta que algo cambie.</summary>
    public bool IsRefused { get; private set; }

    private void Start()
    {
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(Folder)
            {
                IncludeSubdirectories = IsDeep,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                InternalBufferSize = _buffer,
            };
            watcher.Created += (_, e) => Tell(ChangeKind.Appeared, e.Name);
            watcher.Changed += (_, e) => Tell(ChangeKind.Changed, e.Name);
            watcher.Deleted += (_, e) => Tell(ChangeKind.Gone, e.Name);
            watcher.Renamed += (_, e) => Renamed(e.OldName, e.Name);
            watcher.Error += (_, e) => Failed(e.GetException());
            watcher.EnableRaisingEvents = true;
            lock (_sync)
            {
                if (!_closed)
                {
                    (_watcher, watcher) = (watcher, null);
                }
            }
        }
        catch (Exception)
        {
            // Aquí no se puede escuchar. Quien preguntó lo sabe por «Started», y mira él cuando quiera.
        }
        watcher?.Dispose();
        IsRefused = !IsListening;
        _started.TrySetResult(!IsRefused);
    }

    private void Tell(ChangeKind kind, string? name)
    {
        if (IsCounted(name))
        {
            _tell(new Change(Folder, kind, Path.Combine(Folder, name!)));
        }
    }

    /// <summary>Muchos programas guardan con otro nombre y lo cambian al final: si uno de los dos no se cuenta, el otro aparece o se va.</summary>
    private void Renamed(string? from, string? to)
    {
        if (!IsCounted(from))
        {
            Tell(ChangeKind.Appeared, to);
        }
        else if (!IsCounted(to))
        {
            Tell(ChangeKind.Gone, from);
        }
        else
        {
            _tell(new Change(Folder, ChangeKind.Renamed, Path.Combine(Folder, to!), Path.Combine(Folder, from!)));
        }
    }

    private bool IsCounted(string? name) => !string.IsNullOrEmpty(name) && Path.GetFileName(name) is { Length: > 0 } last && !_ignores(last);

    /// <summary>Hubo más de lo que cabe, y sigue escuchando; o el dispositivo se fue, y ya no.</summary>
    private void Failed(Exception error)
    {
        if (error is not InternalBufferOverflowException)
        {
            Stop();
        }

        _tell(new Change(Folder, ChangeKind.Lost, Folder));
    }

    private void Stop()
    {
        FileSystemWatcher? watcher;
        lock (_sync)
        {
            (watcher, _watcher) = (_watcher, null);
        }

        if (watcher is not null)
        {
            _ = Task.Run(watcher.Dispose);   // desde su propio aviso no se puede cerrar, y un disco colgado tarda
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _closed = true;
        }

        Stop();
        _started.TrySetResult(false);
    }
}
