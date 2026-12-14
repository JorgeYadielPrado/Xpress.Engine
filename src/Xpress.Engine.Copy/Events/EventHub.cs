using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Xpress.Engine.Copy.Internal;

/// <summary>Reparte cada evento a todos los suscriptores. Un suscriptor lento pierde los más viejos.</summary>
internal sealed class EventHub
{
    private readonly Lock _sync = new();
    private readonly List<Channel<(long Sequence, CopyEvent Event)>> _subscribers = [];
    private long _sequence;

    /// <summary>El número del último evento publicado (empieza en 0, sin eventos).</summary>
    public long Sequence
    {
        get { lock (_sync) return _sequence; }
    }

    public void Publish(CopyEvent e)
    {
        lock (_sync)
        {
            var sequence = ++_sequence;
            foreach (var subscriber in _subscribers)
                subscriber.Writer.TryWrite((sequence, e));
        }
    }

    public async IAsyncEnumerable<CopyEvent> Subscribe([EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (var (_, e) in SubscribeNumbered(null, ct).ConfigureAwait(false))
            yield return e;
    }

    /// <summary>
    /// Como <see cref="Subscribe"/>, con el número de cada evento: quien lo lea sabe si ya tiene todo
    /// lo publicado hasta un momento dado (<see cref="Sequence"/>). <paramref name="registered"/>
    /// recibe el número del último evento anterior a la suscripción, que nunca llegará.
    /// </summary>
    public async IAsyncEnumerable<(long Sequence, CopyEvent Event)> SubscribeNumbered(Action<long>? registered,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateBounded<(long, CopyEvent)>(new BoundedChannelOptions(10_000)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        long start;
        lock (_sync)
        {
            _subscribers.Add(channel);
            start = _sequence;
        }
        registered?.Invoke(start);
        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
                yield return item;
        }
        finally
        {
            lock (_sync) _subscribers.Remove(channel);
        }
    }

    public void Complete()
    {
        lock (_sync)
        {
            foreach (var subscriber in _subscribers)
                subscriber.Writer.TryComplete();
        }
    }
}
