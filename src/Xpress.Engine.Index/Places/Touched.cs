using System.Threading.Channels;
using Xpress.Engine.Index.Reading;
using Xpress.Engine.Observer;

namespace Xpress.Engine.Index.Places;

/// <summary>Escucha un sitio y junta las carpetas que han cambiado, hasta que alguien las mira.</summary>
internal sealed class Touched : IDisposable
{
    /// <summary>Con más carpetas cambiadas que estas, sale mejor leerlo entero.</summary>
    private const int _most = 5_000;

    private readonly DiskObserver _observer = new();
    private readonly Lock _sync = new();
    private readonly Channel<bool> _news = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Task _reading;
    private HashSet<string> _folders = [];
    private Observation? _observation;
    private bool _isLost;

    public Touched() => _reading = ReadAsync();

    /// <summary>El sistema avisa de lo que cambia ahí.</summary>
    public bool IsListening => _observation?.IsListening ?? false;

    /// <summary>Escucha una carpeta con todo lo de dentro; la de antes, no. Lo que pase desde que vuelve se cuenta.</summary>
    public async Task ListenAsync(string folder, CancellationToken cancel)
    {
        Deafen();
        _observation = _observer.Observe(folder, deep: true);
        try
        {
            await _observation.Started.WaitAsync(TimeSpan.FromSeconds(5), cancel).ConfigureAwait(false);
        }
        catch (TimeoutException) { }   // un disco que no contesta: se leerá de vez en cuando
    }

    public void Deafen()
    {
        _observation?.Dispose();
        _observation = null;
        Take();
    }

    /// <summary>Las carpetas que cambiaron desde la última vez. Con <c>IsLost</c> no se sabe cuáles.</summary>
    public (IReadOnlyCollection<string> Folders, bool IsLost) Take()
    {
        lock (_sync)
        {
            var taken = (_folders, _isLost);
            (_folders, _isLost) = ([], false);
            return taken;
        }
    }

    /// <summary>Que alguien mire ya, haya cambios o no.</summary>
    public void Wake() => _news.Writer.TryWrite(true);

    /// <summary>Espera a que cambie algo, como mucho lo que se diga.</summary>
    public async Task WaitAsync(TimeSpan most, CancellationToken cancel)
    {
        try
        {
            await _news.Reader.ReadAsync(cancel).AsTask().WaitAsync(most, cancel).ConfigureAwait(false);
        }
        catch (TimeoutException) { }
    }

    private async Task ReadAsync()
    {
        await foreach (var changes in _observer.ReadAsync().ConfigureAwait(false))
        {
            lock (_sync)
            {
                foreach (var change in changes)
                {
                    Add(change);
                }

                if (_folders.Count > _most)
                {
                    (_folders, _isLost) = ([], true);
                }

                if (_folders.Count == 0 && !_isLost)
                {
                    continue;
                }
            }
            Wake();
        }
    }

    private void Add(Change change)
    {
        if (change.Kind == ChangeKind.Lost)
        {
            _isLost = true;
            return;
        }
        AddParent(change.Root, change.Path);
        if (change.From is { } from)
        {
            AddParent(change.Root, from);
        }
    }

    /// <summary>Lo que cambia dentro de algo que no se mira no interesa: la papelera, lo oculto, lo que se está copiando.</summary>
    private void AddParent(string root, string path)
    {
        var inside = Path.GetRelativePath(root, path);
        if (!inside.Split(Path.DirectorySeparatorChar).Any(Skipped.IsName))
        {
            _folders.Add(Path.GetDirectoryName(inside) ?? "");
        }
    }

    public void Dispose()
    {
        Deafen();
        _observer.Dispose();
    }
}
