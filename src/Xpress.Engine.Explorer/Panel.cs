using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Una ventana a una carpeta: cada mitad de una pantalla partida, cada pestaña. Solo sabe dónde está, por dónde ha pasado y cómo se
/// ordena; los discos y las copias son de todos. Hay tantos como quiera la interfaz; el que ya no se enseña se cierra.
/// </summary>
internal sealed class Panel : IDisposable
{
    private readonly FolderReader _reader;
    private readonly Lock _sync = new();
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();
    private readonly Func<string, Task<IDisposable?>> _observe;
    private IDisposable? _observed;
    private long _asked;
    private bool _closed;

    /// <param name="observe">Que lo que otros cambien en esa carpeta se cuente, hasta que se cierre.</param>
    internal Panel(FolderReader reader, string folder, Func<string, Task<IDisposable?>> observe)
    {
        _observe = observe;
        _reader = reader;
        Folder = FilePath.Full(folder);
    }

    /// <summary>Dónde está.</summary>
    public string Folder { get; private set; }

    public ViewOptions Options { get; set; } = new();

    public bool CanGoBack
    {
        get
        {
            lock (_sync)
            {
                return _back.Count > 0;
            }
        }
    }

    public bool CanGoForward
    {
        get
        {
            lock (_sync)
            {
                return _forward.Count > 0;
            }
        }
    }

    /// <summary>La carpeta que lo contiene. Null en la raíz.</summary>
    public string? Parent => _reader.Above(Folder);

    /// <summary>Vuelve a leer donde está.</summary>
    public async Task<Listing> RefreshAsync()
    {
        bool isFirst;
        lock (_sync)
        {
            isFirst = _observed is null;
        }

        if (isFirst)
        {
            Keep(Folder, await _observe(Folder).ConfigureAwait(false));
        }

        return await _reader.ListAsync(Folder, Options).ConfigureAwait(false);
    }

    /// <summary>Va a otra carpeta. Si no se puede abrir, lanza y se queda donde estaba.</summary>
    public Task<Listing> GoAsync(string folder) => MoveAsync(FilePath.Full(folder), () =>
    {
        _back.Push(Folder);
        _forward.Clear();
    });

    /// <summary>Sube a la que lo contiene. Null en la raíz.</summary>
    public async Task<Listing?> UpAsync() => Parent is { } parent ? await GoAsync(parent).ConfigureAwait(false) : null;

    /// <summary>Vuelve a la de antes. Null si no hay.</summary>
    public Task<Listing?> BackAsync() => StepAsync(_back, _forward);

    /// <summary>Deshace el volver. Null si no hay.</summary>
    public Task<Listing?> ForwardAsync() => StepAsync(_forward, _back);

    private async Task<Listing?> StepAsync(Stack<string> from, Stack<string> to)
    {
        string? folder;
        lock (_sync)
        {
            from.TryPeek(out folder);
        }

        if (folder is null)
        {
            return null;
        }

        return await MoveAsync(folder, () =>
        {
            from.Pop();
            to.Push(Folder);
        }).ConfigureAwait(false);
    }

    private async Task<Listing> MoveAsync(string folder, Action remember)
    {
        long asked;
        lock (_sync)
        {
            asked = ++_asked;
        }

        var observed = await _observe(folder).ConfigureAwait(false);
        Listing listing;
        try
        {
            listing = await _reader.ListAsync(folder, Options).ConfigureAwait(false);
        }
        catch
        {
            observed?.Dispose();
            throw;
        }
        lock (_sync)
        {
            // Si mientras se leía se pidió ir a otra, manda la última; y a donde ya está, no es ir.
            if (asked == _asked && folder != Folder)
            {
                remember();
                Folder = folder;
            }
        }
        Keep(folder, observed);
        return listing;
    }

    /// <summary>Se observa donde está y nada más.</summary>
    private void Keep(string folder, IDisposable? observed)
    {
        lock (_sync)
        {
            if (!_closed && folder == Folder)
            {
                (observed, _observed) = (_observed, observed);
            }
        }

        observed?.Dispose();
    }

    /// <summary>Ya no se enseña: lo que otros cambien ahí deja de mirarse.</summary>
    public void Dispose()
    {
        IDisposable? observed;
        lock (_sync)
        {
            (observed, _observed, _closed) = (_observed, null, true);
        }

        observed?.Dispose();
    }
}
