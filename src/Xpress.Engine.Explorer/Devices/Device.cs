using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Una carpeta al abrirla.</summary>
/// <param name="Items">Null si no existe.</param>
/// <param name="FromMemory">No se miró el aparato.</param>
internal sealed record Opened(bool IsHere, IReadOnlyList<Item>? Items, Space? Space, bool FromMemory);

/// <summary>
/// Un aparato enchufado: lo que hay en él, lo que se sabe de él y cómo se le pregunta. Es uno, por muchos paneles que lo miren. Todo lo que la app
/// cambia en él pasa por aquí, y por eso lo que se sabe siempre está al día.
/// </summary>
internal sealed class Device(string root, IFileDevice files, DeviceCalls calls, FolderMemory memory, FolderNews news)
{
    private readonly SemaphoreSlim _turn = new(1);
    private IReadOnlyList<string> _skipped = [];
    private Space? _space;

    public string Root => root;

    public TimeSpan HeldFor => files.Editor.HeldFor;

    public DiskView View { get; private set; } = new();

    public FolderMemory Memory => memory;

    public void SetView(DiskView view)
    {
        _skipped = [.. view.Skip.Select(s => FilePath.Full(Path.Combine(root, s.Replace('\\', '/').Trim('/').Replace('/', Path.DirectorySeparatorChar))))];
        View = view;
    }

    /// <summary>Si es una de las carpetas que se saltan, o está dentro de una.</summary>
    public bool IsSkipped(string path) => _skipped.Count > 0 && _skipped.Any(s => FilePath.IsIn(s, path));

    /// <summary>Un aparato hace una cosa pesada cada vez: lo que se le pida mientras, espera su turno.</summary>
    public async Task<IDisposable> TurnAsync(CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel).ConfigureAwait(false);
        return new Turn(_turn);
    }

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        public void Dispose() => turn.Release();
    }

    // ───────── mirar para enseñar: en modo virtual, de lo que se sabe ─────────

    public async Task<Opened> OpenAsync(string folder)
    {
        if (View.FromMemory && Remembered(folder) is { } known) return known;
        var reading = memory.Begin(folder);
        return await ReadAsync(reading, () => (files.IsHere(), files.List(folder), files.Space()), seen =>
        {
            Volatile.Write(ref _space, seen.Item3);
            return new Opened(seen.Item1, seen.Item2, seen.Item3, FromMemory: false);
        }).ConfigureAwait(false);
    }

    /// <summary>Lo que se sabe de una carpeta, al momento. Null si nada.</summary>
    public Opened? Remembered(string folder) => memory.Find(folder) is { } items ? new Opened(true, items, Volatile.Read(ref _space), FromMemory: true) : null;

    /// <summary>Lo que hay en una ruta. Null si nada.</summary>
    public Task<Item?> LookAsync(string path) => View.FromMemory && memory.TryLook(path, out var known) ? Task.FromResult(known) : CheckAsync(path);

    // ───────── mirar de verdad ─────────

    public Task<bool> IsHereAsync() => calls.AskAsync(files.IsHere);

    /// <summary>Lo que hay ahora mismo en una ruta. Null si nada.</summary>
    public Task<Item?> CheckAsync(string path) => calls.AskAsync(() => files.Look(path));

    /// <summary>Lo que tiene ahora mismo una carpeta. Null si no existe.</summary>
    public Task<IReadOnlyList<Item>?> ListAsync(string folder) => ReadAsync(memory.Begin(folder), () => (true, files.List(folder), (Space?)null), seen => seen.Item2);

    /// <summary>Lo que tiene dentro un fichero. Hay que cerrarlo.</summary>
    public async Task<Content> OpenContentAsync(string path) => new(this, calls, await calls.AskAsync(() => files.Open(path)).ConfigureAwait(false));

    private async Task<T> ReadAsync<T>(FolderMemory.Reading reading, Func<(bool IsHere, IReadOnlyList<Item>? Items, Space? Space)> read, Func<(bool, IReadOnlyList<Item>?, Space?), T> answer)
    {
        try
        {
            var seen = await calls.AskAsync(read).ConfigureAwait(false);
            if (seen.IsHere) memory.End(reading, seen.Items);
            return answer(seen);
        }
        finally
        {
            memory.Abandon(reading);
        }
    }

    // ───────── cambiar ─────────

    public async Task CreateFolderAsync(string path)
    {
        await EditAsync(e => e.CreateFolder(path)).ConfigureAwait(false);
        Arrived(Item.NewFolder(path));
    }

    /// <summary>Cambia de nombre o de carpeta.</summary>
    public async Task MoveAsync(Item item, string to, bool replace = false)
    {
        await EditAsync(e => e.Move(item, to, replace)).ConfigureAwait(false);
        Left(item.Path);
        Left(to);
        Arrived(item with { Path = to });
    }

    /// <param name="recycle">Cómo se manda a la papelera. Null, se borra del todo.</param>
    public async Task DeleteAsync(Item item, Action<string>? recycle = null)
    {
        await EditAsync(e =>
        {
            if (recycle is null) e.Delete(item);
            else recycle(item.Path);
        }).ConfigureAwait(false);
        Left(item.Path);
    }

    private async Task EditAsync(Action<IFileEditor> change)
    {
        try
        {
            await calls.AskAsync(() =>
            {
                change(files.Editor);
                return true;
            }).ConfigureAwait(false);
        }
        catch (NoAnswerException)
        {
            memory.Forget(root);   // puede que lo haga más tarde: ya no se sabe cómo está
            throw;
        }
    }

    // ───────── lo que se sabe que cambió ─────────

    /// <summary>Algo está ahí: lo puso la app.</summary>
    public void Arrived(Item item)
    {
        memory.Put(item);
        Tell(item.Path);
    }

    /// <summary>Algo ya no está: lo quitó la app.</summary>
    public void Left(string path)
    {
        memory.Remove(path);
        Tell(path);
    }

    /// <summary>Algo cambió en una carpeta y no se sabe qué: lo que se sabía de ella no vale.</summary>
    public void Doubt(string folder)
    {
        memory.Forget(folder);
        news.Tell(folder);
    }

    private void Tell(string path)
    {
        if (Path.GetDirectoryName(path) is { } folder) news.Tell(folder);
    }
}
