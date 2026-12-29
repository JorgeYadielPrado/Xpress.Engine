namespace Xpress.Engine.Copy.Core;

/// <summary>
/// Lo que una feature puede hacer mientras atiende un mensaje: publicar hechos, pedir E/S y programar
/// esperas. No hace E/S ni espera: solo anota. El coordinador lo aplica al cerrar el turno.
/// </summary>
internal sealed class Turn
{
    private readonly Queue<IFact> _facts = new();
    private readonly List<IEffect> _effects = [];
    private readonly TimerQueue _timers;

    internal Turn(TimerQueue timers) => _timers = timers;

    /// <summary>Cuándo es el turno, para medir y esperar (<see cref="SteadyTime"/>): el mismo para todo lo que pasa en él.</summary>
    public DateTimeOffset Now { get; private set; }

    /// <summary>La fecha y la hora del equipo en este turno. Pueden cambiarlas: no sirven para esperar.</summary>
    public DateTimeOffset Date { get; private set; }

    /// <summary>Publica un hecho: reaccionan las features suscritas, en este mismo turno y en orden.</summary>
    public void Publish(IFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);
        _facts.Enqueue(fact);
    }

    /// <summary>Pide E/S: su trabajador la empieza al cerrar el turno.</summary>
    public void Run(IEffect effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        _effects.Add(effect);
    }

    /// <summary>
    /// Entrega <paramref name="command"/> al coordinador dentro de <paramref name="delay"/>. Con
    /// <paramref name="key"/>, sustituye a la espera anterior con la misma clave.
    /// </summary>
    public void After(TimeSpan delay, ICommand command, object? key = null) =>
        At(Now + (delay < TimeSpan.Zero ? TimeSpan.Zero : delay), command, key);

    /// <summary>Entrega <paramref name="command"/> al coordinador a la hora <paramref name="due"/>.</summary>
    public void At(DateTimeOffset due, ICommand command, object? key = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        _timers.Schedule(due, command, key);
    }

    /// <summary>Quita la espera con esa clave, si la hay.</summary>
    public bool CancelTimer(object key) => _timers.Cancel(key);

    internal void Begin(DateTimeOffset now, DateTimeOffset date)
    {
        (Now, Date) = (now, date);
        _facts.Clear();
        _effects.Clear();
    }

    internal bool TryNextFact(out IFact fact) => _facts.TryDequeue(out fact!);

    internal IReadOnlyList<IEffect> Effects => _effects;

    /// <summary>Un turno que falló a medias: lo que quedaba por propagar y pedir se descarta.</summary>
    internal void Abandon()
    {
        _facts.Clear();
        _effects.Clear();
    }
}
