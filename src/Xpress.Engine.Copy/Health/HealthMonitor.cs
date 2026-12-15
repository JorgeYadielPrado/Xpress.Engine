namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// La salud del engine: apunta los fallos de los servicios de fondo y los borra en cuanto vuelven a
/// responder. Supervisa los bucles de fondo para que ninguno muera en silencio. Tiene su propio
/// candado y no toca el estado de la copia.
/// </summary>
internal sealed class HealthMonitor(IClock clock, Texts texts, CancellationToken shutdown)
{
    // Tras un fallo, se habla de «recuperándose» durante este tiempo; después, de «degradado».
    private static readonly TimeSpan RecoveringFor = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FirstBackoff = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(5);

    private readonly Lock _sync = new();
    // Cada servicio por su código: su nombre se traduce al pedir la salud, en el idioma de ese momento.
    private readonly Dictionary<MessageCode, string> _faults = [];
    private int _faultCount;
    private DateTime _sinceUtc = clock.UtcNow;

    /// <summary>Salud actual. Nunca lanza.</summary>
    public EngineHealthInfo Current
    {
        get
        {
            lock (_sync)
            {
                if (shutdown.IsCancellationRequested)
                    return new EngineHealthInfo(EngineHealth.Stopped, null, null, _faultCount, _sinceUtc);
                if (_faults.Count == 0)
                    return new EngineHealthInfo(EngineHealth.Healthy, null, null, _faultCount, _sinceUtc);
                string? component = null, reason = null;
                foreach (var fault in _faults) { component = texts.Get(fault.Key); reason = fault.Value; break; }
                var state = clock.UtcNow - _sinceUtc < RecoveringFor ? EngineHealth.Recovering : EngineHealth.Degraded;
                return new EngineHealthInfo(state, component, reason, _faultCount, _sinceUtc);
            }
        }
    }

    /// <summary>Apunta un fallo de un servicio. No lanza y no toca la E/S.</summary>
    public void Fault(MessageCode component, Exception error)
    {
        lock (_sync)
        {
            if (_faults.Count == 0) _sinceUtc = clock.UtcNow;
            _faults[component] = texts.Describe(error.GetBaseException());
            _faultCount++;
        }
    }

    /// <summary>El servicio volvió a responder: se borra su fallo.</summary>
    public void Clear(MessageCode component)
    {
        lock (_sync)
        {
            if (_faults.Remove(component) && _faults.Count == 0) _sinceUtc = clock.UtcNow;
        }
    }

    /// <summary>Observa una tarea: si falla, queda apuntado y no se pierde.</summary>
    public void Observe(Task task, MessageCode component)
    {
        _ = task.ContinueWith(
            t =>
            {
                var error = t.Exception?.GetBaseException();
                if (error is not null) Fault(component, error);
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    /// <summary>
    /// Envuelve un bucle de fondo: captura cualquier fallo, lo apunta, espera con backoff y lo
    /// reinicia. Solo termina cuando el engine se cierra. Un bucle no puede morir en silencio.
    /// </summary>
    public async Task SuperviseAsync(MessageCode component, Func<CancellationToken, Task> body, CancellationToken ct)
    {
        var backoff = FirstBackoff;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await body(ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) break;
                Fault(component, new InvalidOperationException(texts.Format(MessageCode.ComponentEnded, texts.Get(component))));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                Fault(component, e);
            }

            try { await Task.Delay(backoff, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { break; }
            backoff = TimeSpan.FromMilliseconds(Math.Min(backoff.TotalMilliseconds * 2, MaxBackoff.TotalMilliseconds));
        }
    }
}
