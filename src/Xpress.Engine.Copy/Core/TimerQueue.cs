namespace Xpress.Engine.Copy.Core;

/// <summary>
/// Las esperas programadas (reintentos, sondas, muestreos). Es del coordinador: solo se toca en su
/// hilo, así que no lleva candado. Un único temporizador del sistema despierta al coordinador cuando
/// vence la primera; no hay una tarea dormida por cada espera.
/// </summary>
internal sealed class TimerQueue
{
    private readonly PriorityQueue<Entry, (DateTimeOffset Due, long Order)> _queue = new();
    private readonly Dictionary<object, Entry> _byKey = [];
    private long _order;

    /// <summary>Esperas vivas.</summary>
    public int Count { get; private set; }

    public void Schedule(DateTimeOffset due, ICommand command, object? key)
    {
        if (key is not null)
        {
            Cancel(key);
        }

        var entry = new Entry(command, key);
        if (key is not null)
        {
            _byKey[key] = entry;
        }

        _queue.Enqueue(entry, (due, _order++));
        Count++;
    }

    public bool Cancel(object key)
    {
        if (!_byKey.Remove(key, out var entry))
        {
            return false;
        }

        entry.Cancelled = true;
        Count--;
        return true;
    }

    /// <summary>Cuándo vence la primera espera viva; null si no hay ninguna.</summary>
    public DateTimeOffset? NextDue
    {
        get
        {
            DropCancelledHead();
            return _queue.TryPeek(out _, out var at) ? at.Due : null;
        }
    }

    /// <summary>Saca, en orden, los comandos que ya vencieron.</summary>
    public List<ICommand> TakeDue(DateTimeOffset now)
    {
        var due = new List<ICommand>();
        while (true)
        {
            DropCancelledHead();
            if (!_queue.TryPeek(out var entry, out var at) || at.Due > now)
            {
                break;
            }

            _queue.Dequeue();
            if (entry.Key is not null)
            {
                _byKey.Remove(entry.Key);
            }

            Count--;
            due.Add(entry.Command);
        }
        return due;
    }

    private void DropCancelledHead()
    {
        while (_queue.TryPeek(out var entry, out _) && entry.Cancelled)
        {
            _queue.Dequeue();
        }
    }

    private sealed class Entry(ICommand command, object? key)
    {
        public ICommand Command { get; } = command;
        public object? Key { get; } = key;
        public bool Cancelled { get; set; }
    }
}
