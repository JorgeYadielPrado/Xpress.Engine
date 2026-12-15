using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace Xpress.Engine.Copy.Internal;

/// <summary>Reparte cada evento a todos los suscriptores. Un suscriptor lento pierde los más viejos.</summary>
internal sealed class EventHub(IClock clock)
{
    private readonly Lock _sync = new();
    private readonly List<Channel<(long Sequence, CopyEvent Event)>> _subscribers = [];
    // El canal de cada tirada abierta: sus eventos desde que se creó (CopyJob.ReadEventsAsync).
    private readonly Dictionary<long, Channel<CopyEvent>> _jobs = [];

    /// <summary>Lo que guarda un canal que nadie lee: los más viejos se pierden.</summary>
    internal const int Capacity = 10_000;
    private long _sequence;

    /// <summary>El número del último evento publicado (empieza en 0, sin eventos).</summary>
    public long Sequence
    {
        get { lock (_sync) return _sequence; }
    }

    public void Publish(CopyEvent e)
    {
        e.At = clock.UtcNow;
        lock (_sync)
        {
            var sequence = ++_sequence;
            foreach (var subscriber in _subscribers)
                subscriber.Writer.TryWrite((sequence, e));
            if (_jobs.Count > 0 && JobOf(e) is { } job && _jobs.TryGetValue(job, out var channel))
            {
                channel.Writer.TryWrite(e);
                // Su último evento: el canal se cierra y quien lo lee termina.
                if (e is JobFinished)
                {
                    channel.Writer.TryComplete();
                    _jobs.Remove(job);
                }
            }
        }
    }

    /// <summary>Abre el canal de una tirada nueva: recibe sus eventos desde ya.</summary>
    public ChannelReader<CopyEvent> OpenJob(long job)
    {
        var channel = Channel.CreateBounded<CopyEvent>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
        });
        lock (_sync)
        {
            if (_closed) channel.Writer.TryComplete();
            else _jobs[job] = channel;
        }
        return channel.Reader;
    }

    private bool _closed;

    /// <summary>La tirada de un evento, o null si no es de ninguna (desconexiones, sesiones, lectores).</summary>
    internal static long? JobOf(CopyEvent e) => e switch
    {
        FileStarted x => x.Transfer.JobId,
        FileCompleted x => x.Transfer.JobId,
        FileSkipped x => x.Transfer.JobId,
        FileRetrying x => x.Transfer.JobId,
        FileFailed x => x.Transfer.JobId,
        FileCancelled x => x.Transfer.JobId,
        FileRequeued x => x.Transfer.JobId,
        FilesNoRoom x => x.JobId,
        NoRoomRequeued x => x.JobId,
        ItemFailed x => x.JobId,
        FileDeleted x => x.JobId,
        FileMoved x => x.JobId,
        JobFinished x => x.JobId,
        SourceRemoved x => x.JobId,
        SourceKept x => x.JobId,
        _ => null,
    };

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
        var channel = Channel.CreateBounded<(long, CopyEvent)>(new BoundedChannelOptions(Capacity)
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
            _closed = true;
            foreach (var subscriber in _subscribers)
                subscriber.Writer.TryComplete();
            foreach (var job in _jobs.Values)
                job.Writer.TryComplete();
            _jobs.Clear();
        }
    }
}
