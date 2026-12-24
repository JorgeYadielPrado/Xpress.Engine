namespace Xpress.Engine.Explorer.Devices;

/// <summary>Un cambio pedido y sin acabar.</summary>
/// <param name="NewName">Al cambiar el nombre, el que tendrá.</param>
internal sealed record OpenEdit(EntryEdit Kind, string Path, string? NewName = null)
{
    private readonly TaskCompletionSource _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Acabó, bien o mal. Nunca falla.</summary>
    public Task Ended => _ended.Task;

    public void End() => _ended.TrySetResult();
}

/// <summary>
/// Lo que se ha pedido cambiar en un aparato y aún no está hecho. Un celular puede tardar lo que tarde el fichero que esté subiendo: mientras, los
/// paneles lo enseñan ya como pedido.
/// </summary>
internal sealed class OpenEdits(FolderNews news)
{
    private readonly Lock _sync = new();
    private readonly List<OpenEdit> _open = [];

    /// <summary>Queda apuntado hasta que se cierra.</summary>
    public IDisposable Begin(params IReadOnlyList<OpenEdit> edits)
    {
        lock (_sync)
        {
            _open.AddRange(edits);
        }

        Tell(edits);
        return new Note(() =>
        {
            lock (_sync)
            {
                _open.RemoveAll(edits.Contains);
            }

            foreach (var edit in edits)
            {
                edit.End();
            }

            Tell(edits);
        });
    }

    public IReadOnlyList<OpenEdit> All
    {
        get
        {
            lock (_sync)
            {
                return [.. _open];
            }
        }
    }

    /// <summary>Si esa carpeta, o una que la contiene, aún se está creando, espera a que esté.</summary>
    public Task CreatedAsync(string path) => Task.WhenAll(All.Where(e => e.Kind == EntryEdit.Creating && FilePath.IsIn(e.Path, path)).Select(e => e.Ended));

    private void Tell(IReadOnlyList<OpenEdit> edits)
    {
        foreach (var edit in edits)
        {
            if (FilePath.Parent(edit.Path) is { } folder)
            {
                news.Tell(folder);
            }
        }
    }

    private sealed class Note(Action end) : IDisposable
    {
        public void Dispose() => end();
    }
}
