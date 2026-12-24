namespace Xpress.Engine.Copy.Core;

/// <summary>Parar un momento la escritura de unos destinos, todos a la vez.</summary>
/// <param name="Quiet">Se llama cuando ya no se escribe nada en ellos.</param>
internal sealed record StopAMoment(IReadOnlyCollection<TargetId> Targets, Action Quiet) : ICommand;

/// <summary>Que sigan, todos a la vez: así entran juntos en la misma lectura.</summary>
internal sealed record GoOn(IReadOnlyCollection<TargetId> Targets) : ICommand;

/// <summary>
/// La pausa interna. En un disco, una sola cosa pesada cada vez: mientras se comprueba, se borra o se mueve algo en él, la escritura
/// espera en su byte y luego sigue. Hacer las dos a la vez hace lentas las dos, sobre todo en discos mecánicos y memorias. No es la pausa
/// del usuario: no se ve y nunca corta un fichero.
/// </summary>
internal sealed class MomentaryPause(IInbox inbox)
{
    /// <summary>Lo que se espera a que acabe el trozo en curso. Es una ayuda, no una condición: si no acaba, se hace igual.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan _slice = TimeSpan.FromMilliseconds(50);

    /// <summary>Para esos destinos hasta que se suelte lo que devuelve. Hay que soltarlo siempre; dos veces no importa.</summary>
    /// <param name="alive">Se llama de vez en cuando mientras se espera: quien vigila sabe que no es un disco colgado.</param>
    public async Task<IDisposable> StopAsync(IReadOnlyCollection<TargetId> targets, Action? alive = null)
    {
        if (targets.Count == 0)
        {
            return new Stopped(null, targets);
        }

        var quiet = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!inbox.Post(new StopAMoment(targets, () => quiet.TrySetResult())))
        {
            return new Stopped(null, targets);   // el motor se cierra
        }

        for (var waited = TimeSpan.Zero; waited < _patience && !quiet.Task.IsCompleted; waited += _slice)
        {
            await quiet.Task.WaitAsync(_slice).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            alive?.Invoke();
        }
        return new Stopped(inbox, targets);
    }

    private sealed class Stopped(IInbox? inbox, IReadOnlyCollection<TargetId> targets) : IDisposable
    {
        private IInbox? _inbox = inbox;

        public void Dispose() => Interlocked.Exchange(ref _inbox, null)?.Post(new GoOn(targets));
    }
}
