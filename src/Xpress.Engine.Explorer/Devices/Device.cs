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

    /// <summary>Por su tipo se sabe cómo mirarlo.</summary>
    public required DeviceType Type { get; init; }

    public DiskView View { get; private set; } = new();

    public FolderMemory Memory => memory;

    public DeviceTraits Traits => files.Traits;

    /// <summary>Lo pedido y sin acabar.</summary>
    public OpenEdits Edits { get; } = new(news);

    public void SetView(DiskView view)
    {
        _skipped = [.. view.Skip.Select(s => FilePath.Full(FilePath.Join(root, s.Replace('\\', '/').Trim('/').Replace('/', Path.DirectorySeparatorChar))))];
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
        var (isHere, seen, space) = await ReadAsync(reading, calls.AskAsync(() => files.IsHere() ? (true, files.Glance(folder), files.Space()) : (false, default, null))).ConfigureAwait(false);
        if (space is not null) Volatile.Write(ref _space, space);
        // Ocupado: lo que se sabe aquí está al día con lo que hizo la app; lo último que vio él, no tanto.
        if (isHere && (seen.IsOld || seen.IsBusy) && Remembered(folder) is { } last) return last;
        if (isHere && seen.IsBusy) throw new BusyException(Texts.Format(TextKey.Busy));
        return new Opened(isHere, seen.Items, space, FromMemory: seen.IsOld);
    }

    /// <summary>Lo que tiene una carpeta, para buscar y contar. En modo virtual, solo lo que se sabe. Null si no se sabe o no existe.</summary>
    public async Task<IReadOnlyList<Item>?> ScanAsync(string folder)
    {
        if (View.FromMemory) return memory.Find(folder);
        return Traits.OneThingAtATime ? (await OpenAsync(folder).ConfigureAwait(false)).Items : await ListAsync(folder).ConfigureAwait(false);
    }

    /// <summary>Lo que se sabe de una carpeta, al momento. Null si nada.</summary>
    public Opened? Remembered(string folder) => memory.Find(folder) is { } items ? new Opened(true, items, Volatile.Read(ref _space), FromMemory: true) : null;

    /// <summary>Lo que hay en una ruta. Null si nada.</summary>
    /// <exception cref="BusyException">Está ocupado y no se sabe.</exception>
    public async Task<Item?> LookAsync(string path)
    {
        if ((View.FromMemory || Traits.OneThingAtATime) && memory.TryLook(path, out var known)) return known;
        if (!Traits.OneThingAtATime) return await CheckAsync(path).ConfigureAwait(false);
        var there = await OpenAsync(FilePath.Parent(path) ?? root).ConfigureAwait(false);
        return (there.Items ?? []).Where(i => Paths.Comparer.Equals(i.Path, path)).Select(i => (Item?)i).FirstOrDefault();
    }

    // ───────── mirar de verdad ─────────

    public Task<bool> IsHereAsync() => calls.AskAsync(files.IsHere);

    /// <summary>Lo que hay ahora mismo en una ruta. Null si nada.</summary>
    public Task<Item?> CheckAsync(string path) => calls.AskPatientlyAsync(() => files.Look(path));

    /// <summary>Lo que tiene ahora mismo una carpeta. Null si no existe.</summary>
    public async Task<IReadOnlyList<Item>?> ListAsync(string folder) =>
        (await ReadAsync(memory.Begin(folder), calls.AskPatientlyAsync(() => (true, new Glimpse(files.List(folder)), (Space?)null))).ConfigureAwait(false)).Seen.Items;

    /// <summary>Lo que tiene dentro un fichero. Hay que cerrarlo.</summary>
    /// <exception cref="IOException">El aparato no deja leer, o el fichero no se puede abrir.</exception>
    public async Task<Content> OpenContentAsync(string path) => Traits.LetsRead
        ? new(this, calls, await calls.AskPatientlyAsync(() => files.Open(path)).ConfigureAwait(false)) : throw new IOException(Texts.Format(TextKey.CannotRead, FilePath.Name(path)));

    /// <summary>Lo que conteste se recuerda, si lo miró ahora.</summary>
    private async Task<(bool IsHere, Glimpse Seen, Space? Space)> ReadAsync(FolderMemory.Reading reading, Task<(bool, Glimpse, Space?)> answer)
    {
        try
        {
            var (isHere, seen, space) = await answer.ConfigureAwait(false);
            if (isHere && seen is { IsOld: false, IsBusy: false }) memory.End(reading, seen.Items);
            return (isHere, seen, space);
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

    /// <summary>Que esté, con las de arriba que falten. Si ya está, nada.</summary>
    public async Task EnsureFolderAsync(string path)
    {
        if (Paths.Comparer.Equals(path, root) || await CheckAsync(path).ConfigureAwait(false) is { IsFolder: true }) return;
        if (FilePath.Parent(path) is { } above) await EnsureFolderAsync(above).ConfigureAwait(false);
        await CreateFolderAsync(path).ConfigureAwait(false);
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
            await calls.AskPatientlyAsync(() =>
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

    /// <summary>De una carpeta se sabe más que antes, aunque en ella no haya cambiado nada.</summary>
    public void TellChanged(string folder) => news.Tell(folder);

    private void Tell(string path)
    {
        if (FilePath.Parent(path) is { } folder) news.Tell(folder);
    }
}
