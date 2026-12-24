using Xpress.Engine.Index.Names;
using Xpress.Engine.Index.Reading;

namespace Xpress.Engine.Index.Places;

/// <summary>
/// Un disco o una carpeta del índice, que se cuida solo: enseña lo que se guardó, lo pone al día, escucha los cambios y sabe cuándo su disco se va y
/// vuelve. Todo lo suyo lo hace una sola tarea, así que un disco colgado solo se para a sí mismo.
/// </summary>
internal sealed class Place : IAsyncDisposable
{
    /// <summary>Con más de esta parte de nombres idos (y no menos de <see cref="_fewGone"/>), se lee otra vez para dejar de cargar con ellos.</summary>
    private const double _mostGone = 0.25;
    private const int _fewGone = 50_000;

    private static readonly TimeSpan _closePatience = TimeSpan.FromSeconds(2);

    private readonly IndexOptions _options;
    private readonly PlaceList _list;
    private readonly VolumeTurns _turns;
    private readonly Action _moved;
    private readonly TreeReader _trees;
    private readonly FolderUpdater _updater;
    private readonly VolumeFinder _finder = new();
    private readonly Touched _touched = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly Task _running;
    private volatile NameStore _store = new();
    private volatile SavedPlace _saved;
    private volatile PlaceState _state = PlaceState.Reading;
    private volatile bool _mustRead = true;
    private DateTimeOffset? _readAt;
    private DateTimeOffset? _unsavedSince;

    /// <param name="moved">Su disco volvió en otra ruta: hay que guardar la lista.</param>
    public Place(SavedPlace saved, IndexOptions options, PlaceList list, VolumeTurns turns, IFolderReader reader, Action moved)
    {
        (_saved, _options, _list, _turns, _moved) = (saved, options, list, turns, moved);
        _trees = new TreeReader(reader, options);
        _updater = new FolderUpdater(reader, _trees, options);
        _running = Task.Run(RunAsync);
    }

    public SavedPlace Saved => _saved;

    public NameStore Store => _store;

    public bool IsConnected => _state != PlaceState.Away;

    public PlaceInfo Info()
    {
        var (store, saved) = (_store, _saved);
        lock (store.Sync)
        {
            return new PlaceInfo(saved.Id, saved.Path, saved.Mark is { Label.Length: > 0 } mark ? mark.Label : null, _state, store.Files, store.Folders, store.Bytes, _readAt);
        }
    }

    /// <summary>Lo lee entero otra vez, en cuanto pueda.</summary>
    public void Refresh()
    {
        _mustRead = true;
        _touched.Wake();
    }

    private async Task RunAsync()
    {
        Load();
        while (!_closing.IsCancellationRequested)
        {
            try
            {
                await StepAsync(_closing.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_closing.IsCancellationRequested) { }
            catch (Exception)
            {
                // Un disco que se quita a media lectura, uno estropeado o algo que nadie previó: se empieza otra vez, y lo que se sabía sigue valiendo.
                _mustRead = true;
                await Task.Delay(_options.LookEvery, _closing.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    private void Load()
    {
        if (StoreFile.Read(_list.NamesOf(_saved.Id)) is not { } saved)
        {
            return;
        }

        (_store, _readAt, _state) = (saved.Store, saved.ReadAt, PlaceState.Updating);
    }

    /// <summary>Lo que toque ahora, una cosa: mirar si está, leerlo, poner al día lo que cambió, guardar o esperar.</summary>
    private async Task StepAsync(CancellationToken cancel)
    {
        if (await _finder.FindAsync(_saved.Path, _saved.Mark, _state is PlaceState.Ready, cancel).ConfigureAwait(false) is not { } spot)
        {
            _touched.Deafen();
            (_state, _mustRead) = (PlaceState.Away, true);
            await _touched.WaitAsync(_options.LookEvery, cancel).ConfigureAwait(false);
            return;
        }
        Remember(spot);
        if (_mustRead || IsOld)
        {
            _state = _readAt is null ? PlaceState.Reading : PlaceState.Updating;
            await _touched.ListenAsync(spot.Path, cancel).ConfigureAwait(false);   // antes de leer: lo que cambie mientras se mira después
            await _turns.RunAsync(spot.Mount, () => ReadAsync(spot, cancel), cancel).ConfigureAwait(false);
            return;
        }
        _state = PlaceState.Ready;
        var (folders, isLost) = _touched.Take();
        if (isLost)
        {
            _mustRead = true;
        }
        else if (folders.Count > 0)
        {
            await UpdateAsync(spot, folders, cancel).ConfigureAwait(false);
        }
        else
        {
            if (_unsavedSince is { } since && DateTimeOffset.UtcNow - since > _options.SaveEvery)
            {
                Save();
            }

            await _touched.WaitAsync(_options.LookEvery, cancel).ConfigureAwait(false);
        }
    }

    /// <summary>Donde nadie avisa de los cambios, lo leído caduca.</summary>
    private bool IsOld => !_touched.IsListening && DateTimeOffset.UtcNow - _readAt > _options.RereadEvery;

    private void Remember(VolumeFinder.Spot spot)
    {
        if (spot.Path == _saved.Path && spot.Mark == _saved.Mark)
        {
            return;
        }

        _saved = _saved with { Path = spot.Path, Mark = spot.Mark };
        _moved();
    }

    private async Task ReadAsync(VolumeFinder.Spot spot, CancellationToken cancel)
    {
        await _options.WaitQuiet(spot.Path, cancel).ConfigureAwait(false);
        _mustRead = false;   // antes: si lo piden mientras se lee, se vuelve a leer
        var fresh = new NameStore();
        if (_readAt is null)
        {
            _store = fresh;   // la primera vez se busca en lo que ya va leído
        }

        await _trees.ReadAsync(fresh, spot.Path, NameStore.Root, cancel).ConfigureAwait(false);
        // Si lo quitaron a media lectura, lo de dentro salió vacío sin error: no vale.
        if (await _finder.FindAsync(spot.Path, spot.Mark, wasThere: false, cancel).ConfigureAwait(false) != spot)
        {
            throw new IOException(spot.Path);
        }

        (_store, _readAt) = (fresh, DateTimeOffset.UtcNow);
        Save();
    }

    private async Task UpdateAsync(VolumeFinder.Spot spot, IReadOnlyCollection<string> folders, CancellationToken cancel)
    {
        await _updater.UpdateAsync(_store, spot.Path, folders, cancel).ConfigureAwait(false);
        _unsavedSince ??= DateTimeOffset.UtcNow;
        lock (_store.Sync)
        {
            if (_store.Gone > _fewGone && _store.Gone > _store.Count * _mostGone)
            {
                _mustRead = true;
            }
        }

        await Task.Delay(_options.UpdateEvery, cancel).ConfigureAwait(false);
    }

    private void Save()
    {
        if (_readAt is not { } readAt)
        {
            return;
        }

        try
        {
            StoreFile.Write(_list.NamesOf(_saved.Id), _store, readAt);
            _unsavedSince = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _unsavedSince = DateTimeOffset.UtcNow; }   // sin sitio: se prueba luego
    }

    /// <summary>Un disco que no contesta no retrasa el cierre: lo suyo se guardó antes o se lee la próxima vez.</summary>
    public async ValueTask DisposeAsync()
    {
        await _closing.CancelAsync().ConfigureAwait(false);
        await _running.WaitAsync(_closePatience).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_running.IsCompleted && _unsavedSince is not null)
        {
            Save();
        }

        _touched.Dispose();
    }
}
