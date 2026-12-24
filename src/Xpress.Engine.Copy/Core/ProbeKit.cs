namespace Xpress.Engine.Copy.Core;

/// <summary>
/// Lo que necesita un trabajador que sondea con plazo: a dónde contesta, dónde sigue su trabajo, dónde
/// se dejan las sondas colgadas (cerrar no las espera), los plazos y la hora.
/// </summary>
internal sealed record ProbeKit(IInbox Inbox, BackgroundWork Work, BackgroundWork Abandoned, EngineTimings Timings, TimeProvider Time)
{
    /// <summary>Para hacer algo pesado en un destino sin que se escriba en él a la vez.</summary>
    public MomentaryPause Pause { get; } = new(Inbox);

    private readonly System.Collections.Concurrent.ConcurrentDictionary<object, Task> _asked = new();

    /// <summary>
    /// Como <see cref="TryAsync"/>, a algo que se pregunta cada poco. Con la vez anterior aún sin contestar se espera
    /// a esa; si tampoco contesta, no se pregunta otra. Cada pregunta colgada se queda con un hilo, y en una noche serían miles.
    /// </summary>
    /// <param name="about">Qué se pregunta, y a quién.</param>
    public async Task<(bool Answered, T? Value)> AskAgainAsync<T>(object about, Func<T> probe)
    {
        if (_asked.TryGetValue(about, out var before) && !before.IsCompleted)
        {
            try
            {
                await before.WaitAsync(Timings.ProbeTimeout, Time).ConfigureAwait(false);
            }
            catch (TimeoutException) { return (false, default); }
        }
        var asking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _asked[about] = asking.Task;
        return await TryAsync(() =>
        {
            try
            {
                return probe();
            }
            finally { asking.TrySetResult(); }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Corre una sonda con plazo (<see cref="EngineTimings.ProbeTimeout"/>, o <paramref name="limit"/>). Si no contesta, se abandona y
    /// se sigue vigilando aparte. Un error de disco es una respuesta: el valor vacío.
    /// </summary>
    public async Task<(bool Answered, T? Value)> TryAsync<T>(Func<T> probe, TimeSpan? limit = null)
    {
        var running = Task.Run(probe);
        try
        {
            return (true, await running.WaitAsync(limit ?? Timings.ProbeTimeout, Time).ConfigureAwait(false));
        }
        catch (TimeoutException)
        {
            Abandoned.Track(running);
            return (false, default);
        }
        catch (Exception e)
        {
            // Uno que no es de disco es un error del motor o de quien lo usa: se deja constancia, y se contesta igual. Quien
            // pregunta siempre recibe respuesta: sin ella, dejaría de vigilar o de copiar para siempre.
            if (e is not (IOException or UnauthorizedAccessException))
            {
                Work.Track(running);
            }

            return (true, default);
        }
    }
}
