using System.Threading.Channels;

namespace Xpress.Engine.Copy.Core;

/// <summary>A dónde se mandan comandos: lo usan la fachada y los trabajadores.</summary>
internal interface IInbox
{
    /// <summary>Manda un comando y vuelve al momento. False si el motor ya se cerró.</summary>
    public bool Post(ICommand command);

    /// <summary>Manda un comando con respuesta; termina cuando el coordinador lo atendió.</summary>
    public Task<TResult> AskAsync<TResult>(IRequest<TResult> request);
}

/// <summary>
/// El buzón del coordinador: un canal sin límite, muchos escritores y un solo lector. Existe antes que
/// el coordinador y que los trabajadores, así que nadie depende de nadie para poder mandar.
/// </summary>
internal sealed class Inbox : IInbox
{
    private readonly Channel<IMessage> _channel = Channel.CreateUnbounded<IMessage>(new UnboundedChannelOptions
    {
        SingleReader = true,
        SingleWriter = false,
        AllowSynchronousContinuations = false,
    });

    internal ChannelReader<IMessage> Reader => _channel.Reader;

    public bool Post(ICommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _channel.Writer.TryWrite(command);
    }

    public Task<TResult> AskAsync<TResult>(IRequest<TResult> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var envelope = new Envelope<TResult>(request);
        if (!_channel.Writer.TryWrite(envelope))
        {
            return Task.FromException<TResult>(new ObjectDisposedException(nameof(Inbox)));
        }

        return envelope.Task;
    }

    /// <summary>El aviso del temporizador del sistema.</summary>
    internal void Wake() => _channel.Writer.TryWrite(Tick.Instance);

    /// <summary>No acepta nada más; el coordinador atiende lo que ya hay y termina.</summary>
    internal void Close() => _channel.Writer.TryComplete();
}

/// <summary>El temporizador del sistema avisa de que venció alguna espera.</summary>
internal sealed class Tick : IMessage
{
    public static Tick Instance { get; } = new();
}

/// <summary>Un comando con respuesta y quien la espera.</summary>
internal abstract class Envelope : IMessage
{
    public abstract void Answer(Routes routes, Turn turn);

    /// <summary>Se contesta al terminar el turno: quien pregunta ya ve las reacciones a lo que pidió.</summary>
    public abstract void Complete();

    public abstract void Fail(Exception error);
}

internal sealed class Envelope<TResult>(IRequest<TResult> request) : Envelope
{
    private readonly TaskCompletionSource<TResult> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TResult _result = default!;

    public Task<TResult> Task => _answer.Task;

    public override void Answer(Routes routes, Turn turn)
    {
        if (!routes.TryRequest(request, out var handle))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.CommandHasNoOwner, request.GetType().Name);
        }

        _result = (TResult)handle(request, turn)!;
    }

    public override void Complete() => _answer.TrySetResult(_result);

    public override void Fail(Exception error) => _answer.TrySetException(error);
}
