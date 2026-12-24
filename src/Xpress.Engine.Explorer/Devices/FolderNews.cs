using System.Collections.Immutable;
using System.Threading.Channels;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Avisa de las carpetas que cambió la app, a quien quiera oírlo. Una que cambia mil veces antes de leerse, sale una.</summary>
internal sealed class FolderNews
{
    private sealed class Listener
    {
        private readonly Channel<string> _folders = Channel.CreateUnbounded<string>();
        private readonly HashSet<string> _unread = new(Paths.Comparer);

        public ChannelReader<string> Reader => _folders.Reader;

        public void Tell(string folder)
        {
            lock (_unread)
            {
                if (!_unread.Add(folder))
                {
                    return;
                }
            }

            _folders.Writer.TryWrite(folder);
        }

        /// <summary>Se va a contar: lo que cambie desde ahora es otra noticia.</summary>
        public void Read(string folder)
        {
            lock (_unread)
            {
                _unread.Remove(folder);
            }
        }

        public void Close() => _folders.Writer.TryComplete();
    }

    private ImmutableArray<Listener> _listeners = [];
    private volatile bool _closed;

    public void Tell(string folder)
    {
        foreach (var listener in _listeners)
        {
            listener.Tell(folder);
        }
    }

    public IAsyncEnumerable<string> ListenAsync(CancellationToken cancel)
    {
        // Se apunta ya, y no al leer el primero: lo que pase entre medias no se pierde.
        var listener = new Listener();
        ImmutableInterlocked.Update(ref _listeners, static (all, l) => all.Add(l), listener);
        if (_closed)
        {
            listener.Close();
        }

        return ReadAsync(listener, cancel);
    }

    private async IAsyncEnumerable<string> ReadAsync(Listener listener, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancel)
    {
        try
        {
            await foreach (var folder in listener.Reader.ReadAllAsync(cancel).ConfigureAwait(false))
            {
                listener.Read(folder);
                yield return folder;
            }
        }
        finally
        {
            ImmutableInterlocked.Update(ref _listeners, static (all, l) => all.Remove(l), listener);
        }
    }

    /// <summary>Quien escucha termina tras lo ya dicho.</summary>
    public void Close()
    {
        _closed = true;
        foreach (var listener in _listeners)
        {
            listener.Close();
        }
    }
}
