namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>Avisa a quien espera de que algo cambió. Quien espera toma <see cref="Next"/> antes de mirar: así no se pierde ninguno.</summary>
internal sealed class Pulse
{
    private TaskCompletionSource _next = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Next => Volatile.Read(ref _next).Task;

    public void Fire() =>
        Interlocked.Exchange(ref _next, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
}

/// <summary>Lo que un destino lleva mientras se le escribe: su último trabajo, si está parado y la RAM que ocupa.</summary>
internal sealed class TargetLine
{
    /// <summary>Lo último que se le encadenó. Solo lo toca el hilo del coordinador.</summary>
    public Task Tail { get; set; } = Task.CompletedTask;

    public TargetHold Hold { get; } = new();

    public TargetRam Ram { get; } = new();
}

/// <summary>
/// La pausa de un destino que se queda en el mismo byte (uno aislado): lo que lee y escribe espera aquí, sin plazo.
/// </summary>
internal sealed class TargetHold
{
    private volatile TaskCompletionSource? _held;

    public void Set(bool held)
    {
        if (held) _held ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        else
        {
            var waiting = _held;
            _held = null;
            waiting?.TrySetResult();
        }
    }

    /// <summary>Espera a que siga. Si no está parado, vuelve al momento.</summary>
    public async ValueTask WaitAsync(CancellationToken cancellationToken)
    {
        while (_held is { } held) await held.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>Lo leído y aún sin escribir de un destino, sumando todos sus ficheros. Pieza hoja segura entre hilos.</summary>
internal sealed class TargetRam
{
    private readonly Pulse _given = new();
    private long _used;

    public long Used => Interlocked.Read(ref _used);

    public void Take(int bytes) => Interlocked.Add(ref _used, bytes);

    public void Give(int bytes)
    {
        Interlocked.Add(ref _used, -bytes);
        _given.Fire();
    }

    /// <summary>Quien esperaba sitio ya no lo quiere: que mire otra vez.</summary>
    public void Recheck() => _given.Fire();

    /// <summary>
    /// Espera a que quepan <paramref name="size"/> bytes más sin pasar de <paramref name="cap"/>, o a que ya no hagan falta. Lo que
    /// ocupa lo está escribiendo el propio destino: siempre acaba habiendo sitio.
    /// </summary>
    public async ValueTask WaitForRoomAsync(int size, long cap, Func<bool> wanted, CancellationToken cancellationToken)
    {
        while (true)
        {
            var next = _given.Next;
            if (!wanted() || Used is 0 || Used + size <= cap) return;
            await next.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
