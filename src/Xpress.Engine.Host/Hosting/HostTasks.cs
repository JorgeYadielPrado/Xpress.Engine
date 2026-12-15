namespace Xpress.Engine.Host.Hosting;

/// <summary>
/// Las tareas de fondo que arranca el host (el pipe de la shell…): ninguna se lanza y se olvida. Al
/// parar, el host espera a que terminen todas, y si una falló su error sale en el registro del host
/// en vez de perderse.
/// </summary>
internal sealed class HostTasks : IHostedService
{
    private readonly Lock _sync = new();
    private readonly List<Task> _tasks = [];

    /// <summary>Apunta una tarea en marcha para esperarla al parar.</summary>
    public void Track(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);
        lock (_sync)
        {
            _tasks.RemoveAll(t => t.IsCompleted && !t.IsFaulted);
            _tasks.Add(task);
        }
    }

    /// <summary>Las que siguen en marcha.</summary>
    public int Running
    {
        get
        {
            lock (_sync) return _tasks.Count(t => !t.IsCompleted);
        }
    }

    Task IHostedService.StartAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Espera a todas (dentro del plazo de parada del host).</summary>
    async Task IHostedService.StopAsync(CancellationToken ct)
    {
        Task[] all;
        lock (_sync) all = [.. _tasks];
        await Task.WhenAll(all).WaitAsync(ct).ConfigureAwait(false);
    }
}
