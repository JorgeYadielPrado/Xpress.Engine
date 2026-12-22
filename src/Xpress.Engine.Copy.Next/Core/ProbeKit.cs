namespace Xpress.Engine.Copy.Next.Core;

/// <summary>
/// Lo que necesita un trabajador que sondea con plazo: a dónde contesta, dónde sigue su trabajo, dónde
/// se dejan las sondas colgadas (cerrar no las espera), los plazos y la hora.
/// </summary>
internal sealed record ProbeKit(IInbox Inbox, BackgroundWork Work, BackgroundWork Abandoned, EngineTimings Timings, TimeProvider Time)
{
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
            if (e is not (IOException or UnauthorizedAccessException)) Work.Track(running);
            return (true, default);
        }
    }
}
