using System.Collections.Immutable;
using System.Threading.Channels;

namespace Xpress.Engine.Copy.Core;

/// <summary>
/// Reparte eventos a quien los lee (la UI, el host, un test). Cada suscriptor tiene su propio canal:
/// uno lento no frena a los demás ni al motor. Publicar nunca bloquea.
/// </summary>
internal sealed class EventHub<T>
{
    private ImmutableArray<Channel<T>> _subscribers = [];
    private volatile bool _completed;

    /// <summary>
    /// Empieza a recibir desde ahora. Se deja de recibir al soltar la suscripción o al cerrar el hub
    /// (entonces el lector termina después de lo ya recibido).
    /// </summary>
    public Subscription Subscribe()
    {
        var channel = Channel.CreateUnbounded<T>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        ImmutableInterlocked.Update(ref _subscribers, static (list, c) => list.Add(c), channel);
        if (_completed)
        {
            channel.Writer.TryComplete();
        }

        return new Subscription(this, channel);
    }

    /// <summary>Lee los eventos desde que empieza a enumerarse hasta que se cancela o se cierra el hub.</summary>
    public async IAsyncEnumerable<T> ReadAllAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var subscription = Subscribe();
        await foreach (var item in subscription.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    public void Publish(T item)
    {
        foreach (var channel in _subscribers)
        {
            channel.Writer.TryWrite(item);
        }
    }

    /// <summary>Cierra el hub: los lectores terminan tras lo ya publicado; los nuevos nacen cerrados.</summary>
    public void Complete()
    {
        _completed = true;
        foreach (var channel in _subscribers)
        {
            channel.Writer.TryComplete();
        }
    }

    /// <summary>Suscriptores vivos (diagnóstico).</summary>
    public int Count => _subscribers.Length;

    private void Remove(Channel<T> channel)
    {
        ImmutableInterlocked.Update(ref _subscribers, static (list, c) => list.Remove(c), channel);
        channel.Writer.TryComplete();
    }

    /// <summary>Una suscripción: su lector y cómo soltarla.</summary>
    internal sealed class Subscription(EventHub<T> hub, Channel<T> channel) : IDisposable
    {
        public ChannelReader<T> Reader => channel.Reader;

        public void Dispose() => hub.Remove(channel);
    }
}
