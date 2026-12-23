using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Una ventana a una carpeta: cada mitad de una pantalla partida, cada pestaña. Solo sabe dónde está, por dónde ha pasado y cómo se
/// ordena; los discos y las copias son de todos. Hay tantos como quiera la interfaz.
/// </summary>
internal sealed class Panel
{
    private readonly FolderReader _reader;
    private readonly Lock _sync = new();
    private readonly Stack<string> _back = new();
    private readonly Stack<string> _forward = new();
    private long _asked;

    internal Panel(FolderReader reader, string folder)
    {
        _reader = reader;
        Folder = FilePath.Full(folder);
    }

    /// <summary>Dónde está.</summary>
    public string Folder { get; private set; }

    public ViewOptions Options { get; set; } = new();

    public bool CanGoBack { get { lock (_sync) return _back.Count > 0; } }

    public bool CanGoForward { get { lock (_sync) return _forward.Count > 0; } }

    /// <summary>La carpeta que lo contiene. Null en la raíz.</summary>
    public string? Parent => Path.GetDirectoryName(Folder);

    /// <summary>Vuelve a leer donde está.</summary>
    public Task<Listing> RefreshAsync() => _reader.ListAsync(Folder, Options);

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
        lock (_sync) from.TryPeek(out folder);
        if (folder is null) return null;
        return await MoveAsync(folder, () =>
        {
            from.Pop();
            to.Push(Folder);
        }).ConfigureAwait(false);
    }

    private async Task<Listing> MoveAsync(string folder, Action remember)
    {
        long asked;
        lock (_sync) asked = ++_asked;
        var listing = await _reader.ListAsync(folder, Options).ConfigureAwait(false);
        lock (_sync)
        {
            // Si mientras se leía se pidió ir a otra, manda la última; y a donde ya está, no es ir.
            if (asked != _asked || folder == Folder) return listing;
            remember();
            Folder = folder;
        }
        return listing;
    }
}
