namespace Xpress.Engine.Copy.Core;

/// <summary>
/// Quién atiende cada mensaje. Las features se apuntan al componer el motor; después no cambia.
/// Un comando y un efecto tienen un único dueño; un hecho, tantas reacciones como haga falta, en el
/// orden en que se apuntaron (ese orden es parte del diseño y lo fija un test).
/// </summary>
internal sealed class Routes
{
    private readonly Dictionary<Type, Action<IMessage, Turn>> _commands = [];
    private readonly Dictionary<Type, Func<IMessage, Turn, object?>> _requests = [];
    private readonly Dictionary<Type, List<Action<IMessage, Turn>>> _reactions = [];
    private readonly Dictionary<Type, List<Action<IMessage>>> _observers = [];
    private readonly Dictionary<Type, Action<IEffect>> _runners = [];

    /// <summary>La feature dueña de un comando.</summary>
    public void Command<T>(Action<T, Turn> handle) where T : ICommand
    {
        ArgumentNullException.ThrowIfNull(handle);
        Own(typeof(T));
        _commands[typeof(T)] = (m, t) => handle((T)m, t);
    }

    /// <summary>La feature dueña de un comando con respuesta.</summary>
    public void Request<T, TResult>(Func<T, Turn, TResult> handle) where T : IRequest<TResult>
    {
        ArgumentNullException.ThrowIfNull(handle);
        Own(typeof(T));
        _requests[typeof(T)] = (m, t) => handle((T)m, t);
    }

    /// <summary>Una reacción a un hecho que cambia estado: corre en el mismo turno.</summary>
    public void Fact<T>(Action<T, Turn> react) where T : IFact
    {
        ArgumentNullException.ThrowIfNull(react);
        List(_reactions, typeof(T)).Add((m, t) => react((T)m, t));
    }

    /// <summary>
    /// Mirar un hecho sin tocar estado (eventos a la UI, diario, historial): corre al cerrar el lote, en
    /// el hilo del coordinador, así que solo encola; nunca hace E/S ni espera.
    /// </summary>
    public void Observe<T>(Action<T> observe) where T : IFact
    {
        ArgumentNullException.ThrowIfNull(observe);
        List(_observers, typeof(T)).Add(m => observe((T)m));
    }

    /// <summary>El trabajador que hace la E/S de un efecto. Empieza el trabajo y vuelve: no espera.</summary>
    public void Effect<T>(Action<T> run) where T : IEffect
    {
        ArgumentNullException.ThrowIfNull(run);
        if (_runners.ContainsKey(typeof(T)))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.EffectHasTwoRunners, typeof(T).Name);
        }

        _runners[typeof(T)] = e => run((T)e);
    }

    internal bool TryCommand(IMessage message, out Action<IMessage, Turn> handle) =>
        _commands.TryGetValue(message.GetType(), out handle!);

    internal bool TryRequest(IMessage message, out Func<IMessage, Turn, object?> handle) =>
        _requests.TryGetValue(message.GetType(), out handle!);

    internal IReadOnlyList<Action<IMessage, Turn>> ReactionsTo(IFact fact) =>
        _reactions.TryGetValue(fact.GetType(), out var list) ? list : [];

    internal IReadOnlyList<Action<IMessage>> ObserversOf(IFact fact) =>
        _observers.TryGetValue(fact.GetType(), out var list) ? list : [];

    internal bool HasObservers => _observers.Count > 0;

    internal bool TryRunner(IEffect effect, out Action<IEffect> run) =>
        _runners.TryGetValue(effect.GetType(), out run!);

    private void Own(Type type)
    {
        if (_commands.ContainsKey(type) || _requests.ContainsKey(type))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.CommandHasTwoOwners, type.Name);
        }
    }

    private static List<T> List<T>(Dictionary<Type, List<T>> map, Type type)
    {
        if (!map.TryGetValue(type, out var list))
        {
            map[type] = list = [];
        }

        return list;
    }
}
