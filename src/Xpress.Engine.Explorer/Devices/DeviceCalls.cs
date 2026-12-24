namespace Xpress.Engine.Explorer.Devices;

/// <summary>
/// Pregunta a un aparato sin quedarse esperándolo: uno colgado no cuelga a quien mira. Mientras no conteste a la que se quedó sin
/// respuesta no se le pregunta otra vez, venga del panel que venga: cada una ocuparía un hilo.
/// </summary>
/// <param name="patience">Lo que se espera lo que tiene que hacerse aunque el aparato esté ocupado con otra cosa.</param>
internal sealed class DeviceCalls(TimeSpan limit, TimeSpan patience)
{
    private Task? _unanswered;

    public Task<T> AskAsync<T>(Func<T> question) => AskAsync(question, limit);

    /// <summary>Lo mismo, dejándole acabar antes lo que tenga entre manos.</summary>
    public Task<T> AskPatientlyAsync<T>(Func<T> question) => AskAsync(question, patience);

    private async Task<T> AskAsync<T>(Func<T> question, TimeSpan wait)
    {
        if (Volatile.Read(ref _unanswered) is { IsCompleted: false })
        {
            throw NoAnswer();
        }

        var answer = Task.Run(question);
        try
        {
            return await answer.WaitAsync(wait).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!answer.IsCompleted)
        {
            Volatile.Write(ref _unanswered, answer);
            throw NoAnswer();
        }
    }

    private static NoAnswerException NoAnswer() => Texts.Error(m => new NoAnswerException(m), TextKey.NoAnswer);
}

/// <summary>El aparato no contesta: lo que se le pidió puede hacerlo más tarde, o nunca.</summary>
internal sealed class NoAnswerException(string message) : IOException(message);
