using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>
/// Borra, del todo o a la papelera. Cada disco, lo suyo y a su turno, con permiso del motor si se copia a él. Lo que no se deja no
/// detiene lo demás: se insiste al final, y lo que quede se dice.
/// </summary>
/// <param name="recycle">Manda una cosa a la papelera. Null: no hay.</param>
internal sealed class Deleter(DeviceTable devices, CopyGuard guard, Action<string>? recycle)
{
    private readonly EmptyFolders _empty = new(guard);

    public Operation Start(IReadOnlyList<string> paths, DeleteOptions options)
    {
        CheckTrash(options.ToTrash);
        var items = Check(paths);
        return new Operation(options.ToTrash ? OperationKind.Recycle : OperationKind.Delete, items, (tally, cancel) => DeleteAsync(items, options, tally, cancel));
    }

    public void CheckTrash(bool toTrash)
    {
        if (toTrash && recycle is null)
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.NoTrash);
        }
    }

    /// <summary>Lo que se va a borrar, sin repetir. Un disco entero, no.</summary>
    public IReadOnlyList<string> Check(IReadOnlyList<string> paths)
    {
        var items = Requested.Outermost(paths);
        foreach (var item in items)
        {
            Requested.NotWholeDisk(devices, item);
        }

        return items;
    }

    /// <param name="items">Lo que contestó <see cref="Check"/>.</param>
    public Task DeleteAsync(IReadOnlyList<string> items, DeleteOptions options, Tally tally, CancellationToken cancel)
    {
        var upTo = options.CleanUpTo is { } folder ? FilePath.Full(folder) : null;
        return Task.WhenAll(items.GroupBy(devices.Of).Select(g => OnDeviceAsync(g.Key, [.. g], options.ToTrash, upTo, tally, cancel)));
    }

    private async Task OnDeviceAsync(Device device, IReadOnlyList<string> paths, bool toTrash, string? upTo, Tally tally, CancellationToken cancel)
    {
        using var pending = device.Edits.Begin([.. paths.Select(p => new OpenEdit(EntryEdit.Deleting, p))]);
        using var turn = await device.TurnAsync(cancel).ConfigureAwait(false);
        try
        {
            tally.Begin();
            if (!await device.IsHereAsync().ConfigureAwait(false))
            {
                throw Texts.Error(m => new IOException(m), TextKey.NotConnected);
            }

            await using (await guard.AskAsync(paths, cancel).ConfigureAwait(false))
            {
                var run = new DeleteRun(device, tally, toTrash ? recycle : null);
                await run.RunAsync(await PiecesAsync(device, paths, toTrash, run, tally, cancel).ConfigureAwait(false), cancel).ConfigureAwait(false);
            }
            if (upTo is not null)
            {
                await _empty.RemoveAsync(device, paths, upTo, cancel).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Lo de este disco. Lo de los demás sigue.
            foreach (var path in paths)
            {
                tally.Failed(path, e.Message, files: 0);
            }
        }
    }

    /// <summary>Todo lo que hay que quitar, en orden: los ficheros y después las carpetas, de las más hondas a las de arriba.</summary>
    private async Task<IReadOnlyList<Item>> PiecesAsync(Device device, IReadOnlyList<string> paths, bool toTrash, DeleteRun run, Tally tally, CancellationToken cancel)
    {
        List<Item> files = [], folders = [];
        foreach (var path in paths)
        {
            cancel.ThrowIfCancellationRequested();
            if (await device.CheckAsync(path).ConfigureAwait(false) is { } item)
            {
                Sort(item);
            }
            else
            {
                tally.Expect(1);
                tally.Gone();
            }
        }
        for (var i = 0; i < folders.Count && !toTrash; i++)
        {
            cancel.ThrowIfCancellationRequested();
            // Dentro puede haber montado otro disco: lo suyo no se pidió.
            if (devices.Of(folders[i].Path) != device)
            {
                throw Texts.Error(m => new InvalidOperationException(m), TextKey.OtherDisk, folders[i].Path);
            }

            try
            {
                foreach (var item in await device.ListAsync(folders[i].Path).ConfigureAwait(false) ?? [])
                {
                    Sort(item);
                }
            }
            catch (UnauthorizedAccessException e) { run.GiveUp(folders[i], e.Message); }
            catch (IOException e) when (e is not NoAnswerException) { continue; }   // puede que se arregle: al ir a quitarla se insiste
        }
        folders.Reverse();
        // Los «._» se van solos con su fichero: al final, para no contar dos veces el mismo trabajo.
        return [.. files.OrderBy(f => FilePath.IsSidecar(f.Path)), .. folders];

        void Sort(Item item)
        {
            if (item is { IsFolder: true, IsLink: false } && !toTrash)
            {
                folders.Add(item);
            }
            else
            {
                files.Add(item);
                tally.Expect(1, item.Length);
            }
        }
    }
}
