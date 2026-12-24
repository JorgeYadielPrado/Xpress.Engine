using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Core;

/// <summary>
/// Las tareas de los trabajadores (lectores, escritores, sondas, guardados). Toda tarea lanzada se
/// apunta aquí: el cierre la espera, con plazo, y si falla se avisa en vez de perderse.
/// </summary>
internal sealed class BackgroundWork
{
    // Cada tarea con su seguimiento (lo que la quita de aquí y avisa si falló): el cierre espera al
    // seguimiento, no a la tarea, para no dar por terminado algo cuyo fallo aún no se avisó.
    private readonly ConcurrentDictionary<Task, Task> _running = new();
    private readonly Action<Exception, object> _fault;

    public BackgroundWork(Action<Exception, object> fault) => _fault = fault ?? throw new ArgumentNullException(nameof(fault));

    /// <summary>Tareas vivas.</summary>
    public int Count => _running.Count;

    /// <summary>Apunta una tarea: se olvida al terminar; si falla (no por cancelación), se avisa.</summary>
    public void Track(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var followed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _running.TryAdd(task, followed.Task);
        task.ContinueWith(static (done, state) =>
        {
            var (self, followed) = ((BackgroundWork, TaskCompletionSource))state!;
            try
            {
                if (done.Exception is { } error)
                {
                    self._fault(error.GetBaseException(), done);
                }
            }
            finally
            {
                self._running.TryRemove(done, out _);
                followed.TrySetResult();
            }
        }, (this, followed), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    /// <summary>Espera a que terminen las tareas vivas, como mucho <paramref name="limit"/>. True si terminaron todas.</summary>
    public async Task<bool> DrainAsync(TimeSpan limit, TimeProvider time)
    {
        // Los seguimientos nunca fallan: terminan cuando su tarea terminó y ya se avisó de su fallo.
        try
        {
            await Task.WhenAll(_running.Values).WaitAsync(limit, time).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
