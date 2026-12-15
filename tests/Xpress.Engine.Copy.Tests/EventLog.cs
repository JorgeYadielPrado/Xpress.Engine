using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// Guarda todos los eventos del engine desde que se crea, para revisarlos al final. Los eventos viajan
/// por un canal y llegan un poco por detrás: por eso cada lectura (<see cref="All"/>, <see cref="Of{T}"/>)
/// espera antes a tener todo lo publicado hasta ese momento. Así, tras <c>Completion</c>, el registro
/// tiene todos los eventos del trabajo (en un CI lento, sin esto, faltaban).
/// </summary>
internal sealed class EventLog : IAsyncDisposable
{
    private static readonly TimeSpan CatchUpLimit = TimeSpan.FromSeconds(10);

    private readonly List<CopyEvent> _events = [];
    private readonly CancellationTokenSource _cts = new();
    private readonly EventHub _hub;
    private Task _reader = Task.CompletedTask;
    private long _received;   // número del último evento recibido (bajo el candado de _events)

    private EventLog(EventHub hub) => _hub = hub;

    public static async Task<EventLog> StartAsync(CopyEngine engine)
    {
        var log = new EventLog(engine.Hub);
        var listening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        log._reader = Task.Run(async () =>
        {
            try
            {
                var events = engine.Hub.SubscribeNumbered(start =>
                {
                    lock (log._events) log._received = start;
                    listening.TrySetResult();
                }, log._cts.Token);
                await foreach (var (sequence, e) in events)
                    lock (log._events)
                    {
                        log._events.Add(e);
                        log._received = sequence;
                    }
            }
            catch (OperationCanceledException) { /* fin del test */ }
            finally { listening.TrySetResult(); }
        });
        await listening.Task;
        return log;
    }

    /// <summary>Todo lo recibido, después de esperar a lo publicado hasta ahora.</summary>
    public List<CopyEvent> All()
    {
        var target = _hub.Sequence;
        var limit = DateTime.UtcNow + CatchUpLimit;
        while (true)
        {
            lock (_events)
                if (_received >= target || _reader.IsCompleted) return [.. _events];
            if (DateTime.UtcNow > limit) throw new TimeoutException("El registro de eventos no alcanzó lo publicado.");
            Thread.Sleep(1);   // solo en los tests: el lector va en otro hilo y llega enseguida
        }
    }

    public IEnumerable<T> Of<T>() => All().OfType<T>();

    /// <summary>Espera a que llegue un evento que aún no ha pasado (los ya pasados están en <see cref="All"/>).</summary>
    public async Task WaitForAsync(Func<CopyEvent, bool> predicate, TimeSpan? timeout = null)
    {
        var limit = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!All().Any(predicate))
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException("No llegó el evento esperado.");
            await Task.Delay(10);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        await _reader;
        _cts.Dispose();
    }
}
