namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// La puerta de un destino: quien escribe pasa por ella en cada operación (empezar, un trozo, dar el nombre). Cerrada, lo que
/// escribe se queda en el mismo byte, sin plazo, y sigue al abrirla: nada se corta. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class TargetHold
{
    // Uno dentro cada vez: o la operación en marcha, o quien la cerró. Por eso, cerrada, no hay nada escribiéndose.
    private readonly SemaphoreSlim _door = new(1, 1);
    private Task _closed = Task.CompletedTask;
    private volatile bool _held;

    /// <summary>Está parado, o a punto: espera a que acabe lo que tiene entre manos.</summary>
    public bool IsHeld => _held;

    /// <summary>Se completa cuando ya no hay nada escribiéndose (si está abierta, ya).</summary>
    public Task Quiet => _closed;

    /// <summary>La cierra o la abre. Solo lo llama el hilo del coordinador.</summary>
    public void Set(bool held)
    {
        if (held == _held)
        {
            return;
        }

        _held = held;
        if (held)
        {
            _closed = _door.WaitAsync();
        }
        else
        {
            var closed = _closed;
            _closed = Task.CompletedTask;
            // Si aún esperaba a entrar, sale en cuanto entre.
            if (closed.IsCompletedSuccessfully)
            {
                _door.Release();
            }
            else
            {
                closed.ContinueWith(_ => _door.Release(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
    }

    /// <summary>Hace algo en el destino cuando la puerta lo deje.</summary>
    public async Task RunAsync(Func<Task> operation, CancellationToken cancel)
    {
        await _door.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            await operation().ConfigureAwait(false);
        }
        finally
        {
            _door.Release();
        }
    }
}
