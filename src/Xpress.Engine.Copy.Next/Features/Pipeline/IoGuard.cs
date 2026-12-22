using Xpress.Engine.Copy.Next.Core;
using System.Globalization;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// Una operación de disco abandonada (no respondió en su plazo, o el motor se cierra). Lo que usaba (un
/// trozo, un parcial, un manejador) lo suelta ella misma cuando por fin vuelva: quien la abandonó no lo toca.
/// </summary>
internal sealed class AbandonedException(ReasonCode code, string? detail) : ReasonException(code, detail);

/// <summary>Lo que no contestó es el origen, no el destino.</summary>
internal sealed class SourceStalledException(string? detail) : ReasonException(ReasonCode.Stalled, detail);

/// <summary>
/// El plazo de cada operación de disco (<see cref="EngineOptions.StallTimeout"/>). Lo que no responde se
/// abandona: el intento falla con <see cref="ReasonCode.Stalled"/> y se reintenta, y la operación colgada
/// sigue vigilada hasta que vuelva, para soltar entonces lo suyo. Mejor fallar un intento que atascarse.
/// Las esperas legítimas (pausa, RAM, turno) nunca pasan por aquí. Lo abandonado se vigila en
/// <paramref name="abandoned"/>, que cerrar el motor no espera: un disco colgado nunca retrasa el cierre.
/// </summary>
internal sealed class IoGuard(TimeSpan timeout, TimeProvider time, BackgroundWork abandoned, CancellationToken closing)
{
    /// <summary>Espera <paramref name="operation"/> con plazo. Si se abandona, <paramref name="release"/> corre cuando vuelva.</summary>
    /// <param name="bytes">Lo que mueve: con más, más plazo (<see cref="DeviceTimeLimit"/>).</param>
    public async Task RunAsync(Task operation, Action? release = null, long bytes = 0)
    {
        try
        {
            await operation.WaitAsync(DeviceTimeLimit.LimitFor(timeout, bytes), time, closing).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException && !operation.IsCompleted)
        {
            abandoned.Track(AfterAsync(operation, release));
            throw Abandoned();
        }
        catch (TimeoutException)
        {
            await operation.ConfigureAwait(false);   // respondió justo al vencer el plazo
        }
    }

    /// <summary>
    /// Como <see cref="RunAsync(Task, Action?, long)"/>, con resultado. Si se abandona, <paramref name="release"/>
    /// recibe el resultado que traiga al volver (un manejador que cerrar, por ejemplo).
    /// </summary>
    public async Task<T> RunAsync<T>(Task<T> operation, Action<T>? release = null, long bytes = 0)
    {
        try
        {
            return await operation.WaitAsync(DeviceTimeLimit.LimitFor(timeout, bytes), time, closing).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException && !operation.IsCompleted)
        {
            abandoned.Track(AfterAsync(operation, release));
            throw Abandoned();
        }
        catch (TimeoutException)
        {
            return await operation.ConfigureAwait(false);
        }
    }

    /// <summary>Una operación síncrona de disco, fuera del hilo de quien la pide, con plazo.</summary>
    public Task RunAsync(Action operation, Action? release = null, long bytes = 0) => RunAsync(Task.Run(operation, CancellationToken.None), release, bytes);

    /// <summary>Una operación síncrona de disco con resultado, fuera del hilo de quien la pide, con plazo.</summary>
    public Task<T> RunAsync<T>(Func<T> operation, Action<T>? release = null) => RunAsync(Task.Run(operation, CancellationToken.None), release);

    /// <summary>Una operación que ya no espera nadie (su intento falló por otro lado): solo se vigila hasta que vuelva.</summary>
    public void Forget(Task operation) => abandoned.Track(AfterAsync(operation, null));

    private AbandonedException Abandoned() => closing.IsCancellationRequested
        ? new AbandonedException(ReasonCode.EngineClosed, null)
        : new AbandonedException(ReasonCode.Stalled, timeout.TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture));

    private static async Task AfterAsync(Task operation, Action? release)
    {
        // Lo que acabe pasándole a la operación ya no importa a nadie: solo se espera a que vuelva.
        await operation.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        release?.Invoke();
    }

    private static async Task AfterAsync<T>(Task<T> operation, Action<T>? release)
    {
        await ((Task)operation).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (release is not null && operation.IsCompletedSuccessfully) release(await operation.ConfigureAwait(false));
    }
}
