namespace Xpress.Engine.Explorer.Devices;

/// <summary>
/// Pregunta a un aparato sin quedarse esperándolo: uno colgado no cuelga a quien mira. Mientras no conteste a la que se quedó sin
/// respuesta no se le pregunta otra vez, venga del panel que venga: cada una ocuparía un hilo.
/// </summary>
internal sealed class DeviceCalls(TimeSpan limit)
{
    private Task? _unanswered;

    public async Task<T> AskAsync<T>(Func<T> question)
    {
        if (Volatile.Read(ref _unanswered) is { IsCompleted: false }) throw NoAnswer();
        var answer = Task.Run(question);
        try { return await answer.WaitAsync(limit).ConfigureAwait(false); }
        catch (TimeoutException) when (!answer.IsCompleted)
        {
            Volatile.Write(ref _unanswered, answer);
            throw NoAnswer();
        }
    }

    private static NoAnswerException NoAnswer() => new(Texts.Format(TextKey.NoAnswer));
}

/// <summary>El aparato no contesta: lo que se le pidió puede hacerlo más tarde, o nunca.</summary>
internal sealed class NoAnswerException(string message) : IOException(message);
