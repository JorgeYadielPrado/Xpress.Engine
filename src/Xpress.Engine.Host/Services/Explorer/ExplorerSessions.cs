namespace Xpress.Engine.Host.Services;

/// <summary>
/// El explorador abierto en un celular. MTP hace una sola operación a la vez y no puede seguir un
/// fichero a medias, así que mientras se explora la copia al teléfono se para entre ficheros
/// (<see cref="PauseAt.NextFile"/>): termina el que está subiendo y suelta el cable. Se para en todos
/// los almacenamientos del teléfono (interno y SD comparten cable) y, al cerrar el explorador, sigue
/// sola. Solo se reanuda lo que se pausó aquí: lo que el usuario ya tenía en pausa, se queda.
/// <para>
/// Con el explorador virtual (<see cref="TargetExplorer.IsVirtual"/>) no se para nada: se navega desde la
/// memoria y el teléfono solo se lee cuando está libre, así que copiar y explorar van a la vez.
/// </para>
/// <para>
/// La interfaz abre y cierra la sesión, y cada vistazo (<c>browse</c>, <c>changed</c>) la mantiene
/// viva; si deja de mirar (se cerró la ventana), caduca a los <see cref="Expiry"/>.
/// </para>
/// </summary>
internal sealed class ExplorerSessions : IDisposable
{
    private readonly CopyEngine _engine;
    private readonly Lock _sync = new();
    private readonly Dictionary<string, Session> _phones = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _timer;

    private sealed class Session
    {
        public HashSet<int> PausedHere { get; } = [];
        public DateTime LastSeenUtc;
    }

    public ExplorerSessions(CopyEngine engine) : this(engine, TimeSpan.FromSeconds(20)) { }

    internal ExplorerSessions(CopyEngine engine, TimeSpan expiry)
    {
        _engine = engine;
        Expiry = expiry;
        var every = TimeSpan.FromTicks(Math.Max(expiry.Ticks / 4, TimeSpan.FromMilliseconds(50).Ticks));
        _timer = new Timer(_ => Expire(), null, every, every);
    }

    /// <summary>Sin vistazos durante este tiempo, la sesión se cierra sola. Por defecto, 20 s.</summary>
    public TimeSpan Expiry { get; }

    /// <summary>
    /// Abre el explorador en ese destino. False si no hay nada que parar: no es un celular, o se explora
    /// en virtual.
    /// </summary>
    public bool Open(Target target)
    {
        if (target.Explorer.IsVirtual || PhoneOf(target) is not { } phone) return false;
        var toPause = new List<Target>();
        lock (_sync)
        {
            if (!_phones.TryGetValue(phone, out var session)) _phones[phone] = session = new Session();
            session.LastSeenUtc = DateTime.UtcNow;
            foreach (var t in _engine.Targets.Where(t => PhoneOf(t) == phone && !t.IsPaused && !session.PausedHere.Contains(t.Id)))
            {
                session.PausedHere.Add(t.Id);
                toPause.Add(t);
            }
        }
        foreach (var t in toPause) t.Pause(PauseAt.NextFile);
        return true;
    }

    /// <summary>Un vistazo al explorador de ese destino: la sesión sigue viva.</summary>
    public void Touch(Target target)
    {
        if (PhoneOf(target) is not { } phone) return;
        // Pasó a virtual con el explorador abierto: ya no hace falta parar la copia.
        if (target.Explorer.IsVirtual) { End(phone); return; }
        lock (_sync)
            if (_phones.TryGetValue(phone, out var session)) session.LastSeenUtc = DateTime.UtcNow;
    }

    /// <summary>Cierra el explorador de ese destino: lo que se pausó aquí sigue copiando.</summary>
    public void Close(Target target)
    {
        if (PhoneOf(target) is { } phone) End(phone);
    }

    /// <summary>¿Se está explorando el teléfono de ese destino (y por eso está en pausa)?</summary>
    public bool IsExploring(int targetId)
    {
        lock (_sync) return _phones.Values.Any(s => s.PausedHere.Contains(targetId));
    }

    /// <summary>El usuario pausó o reanudó ese destino a mano: manda él, ya no se toca al cerrar.</summary>
    public void Forget(int targetId)
    {
        lock (_sync)
            foreach (var session in _phones.Values) session.PausedHere.Remove(targetId);
    }

    private void Expire()
    {
        List<string> expired;
        lock (_sync)
            expired = [.. _phones.Where(p => DateTime.UtcNow - p.Value.LastSeenUtc > Expiry).Select(p => p.Key)];
        foreach (var phone in expired) End(phone);
    }

    private void End(string phone)
    {
        List<int> resume;
        lock (_sync)
        {
            if (!_phones.Remove(phone, out var session)) return;
            resume = [.. session.PausedHere];
        }
        // Fuera del candado: reanudar despierta a los escritores.
        foreach (var id in resume) _engine.FindTarget(id)?.Resume();
    }

    /// <summary>«mtp://serie/» del destino si es un celular (su driver no es una carpeta); si no, null.</summary>
    private static string? PhoneOf(Target target)
    {
        if (target.Driver.Capabilities.FileSystem) return null;
        const string scheme = "mtp://";
        var root = target.Root;
        if (!root.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return null;
        var slash = root.IndexOf('/', scheme.Length);
        return slash < 0 ? root : root[..(slash + 1)];
    }

    public void Dispose() => _timer.Dispose();
}
