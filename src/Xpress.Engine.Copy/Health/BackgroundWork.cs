namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// Tareas sueltas de fondo (comprobar un dispositivo, poner o quitar su marca, cortar su E/S). El
/// cierre del engine las espera todas, también las que lancen otras mientras tanto.
/// </summary>
internal sealed class BackgroundWork(HealthMonitor health)
{
    private readonly List<Task> _tasks = [];

    /// <summary>Sigue una tarea: el cierre la espera.</summary>
    public void Add(Task task)
    {
        lock (_tasks)
        {
            _tasks.RemoveAll(t => t.IsCompleted);
            _tasks.Add(task);
        }
    }

    /// <summary>Sigue una tarea y, si falla, lo apunta en la salud.</summary>
    public void Track(Task task)
    {
        Add(task);
        health.Observe(task, MessageCode.HealthBackground);
    }

    private readonly List<Task> _abandoned = [];

    /// <summary>
    /// Sigue una operación de E/S abandonada por no responder (<see cref="IoGuard"/>): el cierre la
    /// espera, pero con tope, porque puede no volver nunca.
    /// </summary>
    public void AddAbandoned(Task task)
    {
        lock (_abandoned)
        {
            _abandoned.RemoveAll(t => t.IsCompleted);
            _abandoned.Add(task);
        }
    }

    /// <summary>Abandonadas que aún no han vuelto.</summary>
    public int AbandonedPending
    {
        get { lock (_abandoned) return _abandoned.Count(t => !t.IsCompleted); }
    }

    /// <summary>
    /// Espera hasta que no quede ninguna, y a lo abandonado como mucho <paramref name="abandonedLimit"/>.
    /// Nunca lanza: nada debe impedir el cierre.
    /// </summary>
    public async Task DrainAsync(TimeSpan abandonedLimit)
    {
        await DrainAsync().ConfigureAwait(false);
        Task[] abandoned;
        lock (_abandoned) abandoned = [.. _abandoned.Where(t => !t.IsCompleted)];
        if (abandoned.Length == 0) return;
        try { await Task.WhenAll(abandoned).WaitAsync(abandonedLimit).ConfigureAwait(false); }
        catch (TimeoutException) { health.Fault(MessageCode.HealthAbandonedIoOnClose, new TimeoutException()); }
        catch (Exception e) when (e is not OutOfMemoryException) { health.Fault(MessageCode.HealthAbandonedIo, e); }
    }

    /// <summary>Espera hasta que no quede ninguna. Nunca lanza: nada debe impedir el cierre.</summary>
    public async Task DrainAsync()
    {
        while (true)
        {
            Task[] pending;
            lock (_tasks)
            {
                _tasks.RemoveAll(t => t.IsCompleted);
                pending = [.. _tasks];
            }
            if (pending.Length == 0) return;
            try { await Task.WhenAll(pending).ConfigureAwait(false); }
            catch (Exception) { /* cada una ya trata sus errores; nada debe impedir el cierre */ }
        }
    }
}
