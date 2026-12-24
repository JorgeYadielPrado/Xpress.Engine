using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Xpress.Engine.Observer;

/// <summary>
/// Se entera de lo que cambia en unas carpetas, lo haga quien lo haga, y lo cuenta por tandas. No sabe para qué se quiere ni mira qué hay: dice dónde
/// pasó algo. Lo que no se observaba cuando pasó no se puede saber.
/// </summary>
internal sealed class DiskObserver(ObserverOptions? options = null) : IDisposable
{
    private readonly ObserverOptions _options = options ?? new ObserverOptions();
    private readonly Lock _sync = new();
    private readonly List<Observation> _open = [];
    private readonly Gathered _gathered = new((options ?? new ObserverOptions()).MostGathered);
    private readonly Channel<bool> _news = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private bool _closed;

    /// <summary>Empieza a observar una carpeta. Vuelve al momento; <see cref="Observation.Started"/> dice desde cuándo se escucha.</summary>
    /// <param name="folder">Su ruta completa.</param>
    /// <param name="deep">También lo de dentro de sus carpetas: un disco entero, con la de su raíz.</param>
    public Observation Observe(string folder, bool deep)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            var observation = new Observation(folder, deep, _options.Ignores, Add);
            _open.RemoveAll(o => o.Started.IsCompleted && !o.IsListening);
            _open.Add(observation);
            return observation;
        }
    }

    private void Add(Change change)
    {
        lock (_sync)
        {
            if (_closed)
            {
                return;
            }

            _gathered.Add(change);
        }
        _news.Writer.TryWrite(true);
    }

    /// <summary>Los cambios, por tandas y en orden. Los lee uno solo. Termina al cerrarlo.</summary>
    public async IAsyncEnumerable<IReadOnlyList<Change>> ReadAsync([EnumeratorCancellation] CancellationToken cancel = default)
    {
        while (await _news.Reader.WaitToReadAsync(cancel).ConfigureAwait(false))
        {
            await Task.Delay(_options.Gather, cancel).ConfigureAwait(false);
            _news.Reader.TryRead(out _);   // antes de cogerlos: el que llegue mientras vuelve a avisar
            IReadOnlyList<Change> changes;
            lock (_sync)
            {
                changes = _gathered.Take();
            }

            if (changes.Count > 0)
            {
                yield return changes;
            }
        }
    }

    public void Dispose()
    {
        List<Observation> open;
        lock (_sync)
        {
            _closed = true;
            open = [.. _open];
            _open.Clear();
        }
        foreach (var observation in open)
        {
            observation.Dispose();
        }

        _news.Writer.TryComplete();
    }
}
