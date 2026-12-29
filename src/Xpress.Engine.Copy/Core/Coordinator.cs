namespace Xpress.Engine.Copy.Core;

/// <summary>
/// El único dueño del estado del motor. Recibe comandos por un canal y los atiende de uno en uno, en
/// un solo hilo lógico: por eso el estado de las features no lleva candados. Cada mensaje es un turno:
/// la feature dueña lo atiende, los hechos que publica se propagan a sus reacciones en ese mismo turno,
/// y al cerrar el lote se empiezan los efectos (E/S), se avisa a los observadores y se programa el
/// temporizador.
/// <para>Nunca hace E/S ni espera dentro de un turno. Los mensajes le llegan por su <see cref="Inbox"/>.</para>
/// </summary>
internal sealed class Coordinator : IAsyncDisposable
{
    /// <summary>Mensajes por lote antes de empezar efectos y avisar: equilibra latencia y coste.</summary>
    internal const int BatchLimit = 256;

    private readonly Inbox _inbox;
    private readonly Routes _routes;
    private readonly TimeProvider _time;
    private readonly Action<Exception, object> _fault;
    private readonly TimerQueue _timers = new();
    private readonly Turn _turn;
    private readonly ITimer _wake;
    private readonly List<IFact> _observed = [];
    private readonly List<IEffect> _effects = [];
    private readonly Task _loop;
    private DateTimeOffset? _armedFor;
    private long _processed;

    /// <param name="inbox">De dónde lee los mensajes.</param>
    /// <param name="routes">Quién atiende cada mensaje.</param>
    /// <param name="time">La hora y los temporizadores del motor.</param>
    /// <param name="fault">
    /// A quién avisar si una feature lanza: es un fallo de programación. El turno se abandona y el
    /// coordinador sigue con el siguiente mensaje; el motor no se cae.
    /// </param>
    public Coordinator(Inbox inbox, Routes routes, TimeProvider time, Action<Exception, object> fault)
    {
        _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _fault = fault ?? throw new ArgumentNullException(nameof(fault));
        _turn = new Turn(_timers);
        _wake = _time.CreateTimer(static state => ((Inbox)state!).Wake(), _inbox, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _loop = RunAsync();
    }

    /// <summary>Mensajes atendidos desde que arrancó (diagnóstico).</summary>
    public long Processed => Interlocked.Read(ref _processed);

    /// <summary>
    /// Cierra el buzón y espera a que se atienda lo que ya estaba dentro. Las esperas programadas que no
    /// vencieron se descartan: quien las programó decide al cerrar qué hacer con su trabajo.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        _inbox.Close();
        await _loop.ConfigureAwait(false);
        await _wake.DisposeAsync().ConfigureAwait(false);
    }

    private async Task RunAsync()
    {
        await Task.Yield();
        var reader = _inbox.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            // Pase lo que pase se sigue con lo siguiente: si este bucle acaba, el motor está muerto.
            try
            {
                RunBatch(reader);
            }
            catch (Exception e)
            {
                Report(e, this);
            }
        }
    }

    private void RunBatch(System.Threading.Channels.ChannelReader<IMessage> reader)
    {
        var count = 0;
        while (count < BatchLimit && reader.TryRead(out var message))
        {
            Handle(message);
            count++;
        }
        Interlocked.Add(ref _processed, count);
        CloseBatch();
    }

    private void Handle(IMessage message)
    {
        if (message is Tick)
        {
            // El temporizador ya disparó: al cerrar el lote se vuelve a programar, aunque disparase
            // un pelo antes de hora y no venciera nada.
            _armedFor = null;
            foreach (var due in _timers.TakeDue(_time.Steady()))
            {
                Handle(due);
            }

            return;
        }

        _turn.Begin(_time.Steady(), _time.GetUtcNow());
        try
        {
            switch (message)
            {
                case Envelope envelope:
                    envelope.Answer(_routes, _turn);
                    break;
                case ICommand command when _routes.TryCommand(command, out var handle):
                    handle(command, _turn);
                    break;
                default:
                    throw Texts.Error(m => new InvalidOperationException(m), TextKey.CommandHasNoOwner, message.GetType().Name);
            }
            while (_turn.TryNextFact(out var fact))
            {
                foreach (var react in _routes.ReactionsTo(fact))
                {
                    react(fact, _turn);
                }

                if (_routes.HasObservers)
                {
                    _observed.Add(fact);
                }
            }
            _effects.AddRange(_turn.Effects);
            if (message is Envelope answered)
            {
                answered.Complete();
            }
        }
        catch (Exception e)
        {
            _turn.Abandon();
            if (message is Envelope failed)
            {
                failed.Fail(e);
            }

            Report(e, message);
        }
    }

    private void CloseBatch()
    {
        foreach (var effect in _effects)
        {
            try
            {
                if (!_routes.TryRunner(effect, out var run))
                {
                    throw Texts.Error(m => new InvalidOperationException(m), TextKey.EffectHasNoRunner, effect.GetType().Name);
                }

                run(effect);
            }
            catch (Exception e)
            {
                Report(e, effect);
            }
        }
        _effects.Clear();

        foreach (var fact in _observed)
        {
            foreach (var observe in _routes.ObserversOf(fact))
            {
                try
                {
                    observe(fact);
                }
                catch (Exception e) { Report(e, fact); }
            }
        }
        _observed.Clear();

        ArmTimer();
    }

    /// <summary>Programa el temporizador del sistema para la primera espera, si cambió.</summary>
    private void ArmTimer()
    {
        var next = _timers.NextDue;
        if (next == _armedFor)
        {
            return;
        }

        _armedFor = next;
        if (next is not { } due)
        {
            _wake.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        var wait = due - _time.Steady();
        _wake.Change(wait < TimeSpan.Zero ? TimeSpan.Zero : wait, Timeout.InfiniteTimeSpan);
    }

    private void Report(Exception error, object source)
    {
        try
        {
            _fault(error, source);
        }
        catch (Exception)
        {
            return;   // quien recibe los fallos falló a su vez: no hay a quién más avisar, y el motor sigue
        }
    }
}
