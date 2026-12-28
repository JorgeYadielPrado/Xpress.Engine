using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Phones;

/// <summary>
/// Un teléfono, es decir, un cable: su conexión abierta y el candado que hace que nunca haya dos
/// operaciones a la vez (MTP solo sabe hacer una). Lo comparten sus almacenamientos (interno y
/// tarjeta SD son dos destinos, pero un solo teléfono).
/// <para>
/// Copiar un fichero, a él o desde él, tiene el candado desde que se abre hasta que se acaba con él: lo demás
/// (mirar qué hay, la marca) espera a que termine el fichero en curso, nunca lo corta.
/// </para>
/// <para>
/// Ante cualquier error la conexión se cierra y se vuelve a abrir en la siguiente operación, con
/// los ids olvidados: después de un error no se sabe en qué estado quedó. Si una operación no
/// vuelve en <see cref="Watchdog"/>, se cancela (<c>IPortableDevice.Cancel</c>) y el teléfono se da
/// por desconectado un momento (<see cref="Hung"/>), así el engine no gasta reintentos.
/// </para>
/// <para>
/// Sin turnos durante <see cref="IdleClose"/>, la conexión se cierra: abierta, Windows no deja a otros
/// programas (el Explorador) usar el teléfono, aunque la app esté quieta. Durante una copia los turnos van
/// seguidos y no se cierra. Al reabrir se vuelven a buscar los ids; lo visto se queda.
/// </para>
/// <para>
/// Tras un error se mira en el momento si el teléfono sigue ahí (se vuelve a abrir). Si no, «no está»
/// (<see cref="Present"/>) hasta que se pueda abrir otra vez: la lista de teléfonos tarda en
/// enterarse y, mientras, el engine gastaría reintentos por un cable quitado.
/// </para>
/// </summary>
internal sealed class MtpPhone(IMtpConnector connector)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    // Cuántos esperan ahora el teléfono: quien llega después no se les cuela.
    private int _waiting;
    private readonly Lock _sync = new();
    private IMtpSession? _session;
    private string? _pnpId;
    private long _hungUntilTicks;
    private volatile bool _gone;

    // Solo con el candado: ids de carpetas por ruta y lo que hay en cada carpeta ya mirada.
    private readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, MtpEntry>> _listings = new(StringComparer.Ordinal);
    // Solo con el candado: la ruta («almacenamiento/ruta») de cada carpeta cuyo id se conoce.
    private readonly Dictionary<string, string> _pathOf = new(StringComparer.Ordinal);

    // Con _sync (hoja), sin el candado del teléfono: lo último que se vio en cada carpeta, por ruta.
    // Sobrevive a Drop: es lo que enseña el explorador mientras el teléfono está ocupado.
    private readonly Dictionary<string, Seen> _seen = new(StringComparer.OrdinalIgnoreCase);
    private volatile string? _copying;

    /// <summary>Lo que se vio en una carpeta y cuándo.</summary>
    internal sealed record Seen(IReadOnlyList<MtpEntry> Entries, DateTime AtUtc);

    /// <summary>El fichero que se está copiando ahora, a él o desde él (su ruta dentro del almacenamiento), o null.</summary>
    public string? Copying => _copying;

    /// <summary>Lo último que se vio en esa carpeta (ruta con «/», «» la raíz), o null si nunca se miró.</summary>
    public Seen? SeenAt(string storageId, string path)
    {
        lock (_sync)
        {
            return _seen.TryGetValue(Key(storageId, path), out var seen) ? seen : null;
        }
    }

    private static string Key(string storageId, string path) => storageId + "/" + path;

    /// <summary>Lo que puede tardar una operación antes de darla por colgada. Por defecto, 60 s.</summary>
    public TimeSpan Watchdog { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Tras colgarse, cuánto se da por desconectado. Por defecto, 10 s.</summary>
    public TimeSpan HungPause { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Sin usarlo este tiempo, se cierra la conexión para que otros programas puedan usar el teléfono.
    /// Por defecto, 2 s. <see cref="Timeout.InfiniteTimeSpan"/>: nunca.
    /// </summary>
    public TimeSpan IdleClose { get; init; } = TimeSpan.FromSeconds(2);

    private Timer? _idleTimer;
    private long _releasedTicks;

    /// <summary>¿Tiene ahora la conexión abierta? (para el diagnóstico y los tests).</summary>
    public bool IsOpen
    {
        get
        {
            lock (_sync)
            {
                return _session is not null;
            }
        }
    }

    // Se soltó el teléfono: si nadie lo vuelve a coger en IdleClose, se cierra la conexión.
    private void Released()
    {
        Interlocked.Exchange(ref _releasedTicks, DateTime.UtcNow.Ticks);
        if (IdleClose == Timeout.InfiniteTimeSpan)
        {
            return;
        }

        lock (_sync)
        {
            if (_session is null)
            {
                return;
            }

            _idleTimer ??= new Timer(_ => CloseIfIdle());
            _idleTimer.Change(IdleClose, Timeout.InfiniteTimeSpan);
        }
    }

    // Desde el temporizador: solo si está libre ahora y lleva IdleClose sin usarse (y no copia nada).
    private void CloseIfIdle()
    {
        if (!_gate.Wait(0))
        {
            return;   // en uso: al soltarlo se vuelve a armar
        }

        try
        {
            var idle = DateTime.UtcNow - new DateTime(Interlocked.Read(ref _releasedTicks), DateTimeKind.Utc);
            if (idle < IdleClose || _copying is not null)
            {
                lock (_sync)
                {
                    _idleTimer?.Change(IdleClose - idle > TimeSpan.Zero ? IdleClose - idle : IdleClose, Timeout.InfiniteTimeSpan);
                }

                return;
            }
            Drop();
        }
        finally { _gate.Release(); }
    }

    /// <summary>¿Se colgó hace poco? Entonces «no está».</summary>
    public bool Hung => DateTime.UtcNow.Ticks < Interlocked.Read(ref _hungUntilTicks);

    /// <summary>El último error al cancelar una operación colgada (para el diagnóstico).</summary>
    public Exception? LastCancelError { get; private set; }

    /// <summary>
    /// Lo mismo, sin esperar más de <paramref name="timeout"/> (las sondas). Con <paramref name="patience"/>, después
    /// aguanta eso el «ocupado» del propio teléfono (<see cref="Lease.Patience"/>).
    /// </summary>
    public Lease Enter(string pnpId, TimeSpan timeout, TimeSpan? patience = null)
    {
        // Ocupado: no es un fallo del fichero, el motor lo vuelve a encolar sin gastar reintentos.
        if (!Wait(timeout))
        {
            throw new ReasonException(ReasonCode.DeviceBusy);
        }

        return new Lease(this, pnpId) { Patience = patience };
    }

    /// <summary>«Ocupado» de WPD (ERROR_BUSY, 0x800700AA): otro está usando el teléfono ahora.</summary>
    internal static bool IsBusy(Exception e) => e.HResult == unchecked((int)0x800700AA) || e.InnerException is { } inner && IsBusy(inner);

    /// <summary>
    /// El teléfono dejó de atender aunque Windows aún lo enumere (se está desconectando o reconectando):
    /// ERROR_DEVICE_UNREACHABLE (0x80070141), ERROR_GEN_FAILURE (0x8007001F),
    /// ERROR_DEVICE_NOT_CONNECTED (0x8007048F) o ERROR_NOT_READY (0x80070015). No es un fallo del fichero.
    /// </summary>
    internal static bool IsUnreachable(Exception e) => e.HResult is unchecked((int)0x80070141) or unchecked((int)0x8007001F)
        or unchecked((int)0x8007048F) or unchecked((int)0x80070015) || e.InnerException is { } inner && IsUnreachable(inner);

    /// <summary>
    /// No atiende: durante <see cref="HungPause"/> se da por que no está, como al colgarse. Así el motor lo
    /// ve desconectado y no reabre una sesión que vuelve a fallar en cada intento.
    /// </summary>
    private void OnUnreachable() => Interlocked.Exchange(ref _hungUntilTicks, (DateTime.UtcNow + HungPause).Ticks);

    private const int _busyAttempts = 5;
    private static readonly TimeSpan _busyPause = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan _longestBusyPause = TimeSpan.FromSeconds(1);

    /// <summary>Lo coge solo si está libre ahora mismo; si no, null (está copiando).</summary>
    public Lease? TryEnter(string pnpId) => _gate.Wait(0) ? new Lease(this, pnpId) : null;

    // Espera el candado contando que se espera.
    private bool Wait(TimeSpan timeout)
    {
        // Quien ya espera (el explorador que crea o borra) pasa antes que quien llega (la copia, que
        // pide el teléfono para el fichero siguiente): si no, la copia se lo quedaría fichero tras fichero.
        if (Volatile.Read(ref _waiting) == 0 && _gate.Wait(0))
        {
            return true;
        }

        Interlocked.Increment(ref _waiting);
        try
        {
            return _gate.Wait(timeout);
        }
        finally { Interlocked.Decrement(ref _waiting); }
    }

    /// <summary>El teléfono cogido: solo quien lo tiene habla con él, y lo suelta una vez.</summary>
    public sealed class Lease : IDisposable
    {
        private readonly MtpPhone _phone;
        private readonly string _pnpId;
        private int _released;

        internal Lease(MtpPhone phone, string pnpId)
        {
            _phone = phone;
            _pnpId = pnpId;
        }

        /// <summary>
        /// Lo que aguanta el «ocupado» del teléfono en todo lo que se haga con él cogido, mirar incluido. Lo que pide el usuario
        /// (crear, borrar) no falla porque el teléfono esté un rato atareado: tras crear o borrar, Android vuelve a mirar su
        /// almacenamiento. Null: unos pocos intentos.
        /// </summary>
        public TimeSpan? Patience { get; init; }

        /// <summary>
        /// Hace una operación que se puede repetir (mirar, crear carpeta, abrir subida, renombrar,
        /// borrar, leer). Si el teléfono contesta «ocupado» (otro programa lo está usando), espera un
        /// poco y la repite antes de darla por fallida: hasta <see cref="Patience"/>.
        /// </summary>
        public T Run<T>(Func<IMtpSession, T> operation) => Run((session, _) => operation(session));

        private T Run<T>(Func<IMtpSession, Action, T> operation)
        {
            var until = DateTime.UtcNow + Patience;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return Once(operation);
                }
                catch (Exception e) when (IsBusy(e) && (until is { } limit ? DateTime.UtcNow < limit : attempt < _busyAttempts))
                {
                    var pause = _busyPause * attempt;
                    Thread.Sleep(pause < _longestBusyPause ? pause : _longestBusyPause);
                }
            }
        }

        public void Run(Action<IMtpSession> operation) => Run(s => { operation(s); return true; });

        /// <summary>
        /// Hace una operación una sola vez, con plazo: las de una subida en curso (escribir, confirmar,
        /// descartar), que no se pueden repetir. Si falla, la conexión se cierra y se reabre la próxima vez.
        /// </summary>
        public T Once<T>(Func<IMtpSession, T> operation) => Once((session, _) => operation(session));

        /// <summary>Lo mismo, con algo a lo que llamar cada vez que contesta: su plazo empieza otra vez.</summary>
        private T Once<T>(Func<IMtpSession, Action, T> operation)
        {
            var session = _phone.Session(_pnpId);
            using var watch = new Timer(_ => _phone.OnHang(session), null, _phone.Watchdog, Timeout.InfiniteTimeSpan);
            try
            {
                return operation(session, () => watch.Change(_phone.Watchdog, Timeout.InfiniteTimeSpan));
            }
            catch (Exception e) when (IsBusy(e))
            {
                throw;   // ocupado no es un fallo de la conexión: se queda abierta
            }
            catch (OperationCanceledException e)
            {
                // Cancel (teléfono colgado) no es cancelar la copia: es un fallo del teléfono.
                _phone.Drop();
                _phone.CheckStillThere(_pnpId);
                throw DeviceTexts.Error(m => new IOException(m, e), PhoneProblem.PhoneNoResponse);
            }
            catch (Exception e)
            {
                _phone.Drop();
                if (IsUnreachable(e))
                {
                    _phone.OnUnreachable();
                }
                else
                {
                    _phone.CheckStillThere(_pnpId);
                }

                throw;
            }
        }

        public void Once(Action<IMtpSession> operation) => Once(s => { operation(s); return true; });

        /// <summary>Lo que hay en una carpeta, por nombre (de la caché si ya se miró).</summary>
        public Dictionary<string, MtpEntry> List(string folderId)
        {
            if (_phone._listings.TryGetValue(folderId, out var known))
            {
                return known;
            }

            var entries = Run((s, beat) => s.Children(folderId, beat));
            var byName = new Dictionary<string, MtpEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                byName.TryAdd(entry.Name, entry);
            }

            _phone._listings[folderId] = byName;
            if (_phone._pathOf.TryGetValue(folderId, out var key))
            {
                lock (_phone._sync)
                {
                    _phone._seen[key] = new Seen([.. byName.Values], DateTime.UtcNow);
                }
            }

            return byName;
        }

        /// <summary>Se empieza a copiar ese fichero, a él o desde él (o null: ya no se copia nada).</summary>
        public void Copying(string? path) => _phone._copying = path;

        /// <summary>
        /// Una carpeta se renombró o se borró: se olvidan su id, los de dentro y lo que se vio en ellas.
        /// </summary>
        public void ForgetTree(string storageId, string path)
        {
            var key = Key(storageId, path);
            bool Under(string k) => k.Equals(key, StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "/", StringComparison.OrdinalIgnoreCase);
            foreach (var k in _phone._folders.Keys.Where(Under).ToList())
            {
                var id = _phone._folders[k];
                _phone._folders.Remove(k);
                _phone._listings.Remove(id);
                _phone._pathOf.Remove(id);
            }
            lock (_phone._sync)
            {
                foreach (var k in _phone._seen.Keys.Where(Under).ToList())
                {
                    _phone._seen.Remove(k);
                }
            }
        }

        /// <summary>
        /// Se creó <paramref name="entry"/> en esa carpeta: se apunta en lo ya visto, sin volver a leer
        /// la carpeta entera del teléfono (con miles de fotos, eso tarda).
        /// </summary>
        public void Added(string parentId, MtpEntry entry)
        {
            if (_phone._listings.TryGetValue(parentId, out var known))
            {
                known[entry.Name] = entry;
                if (_phone._pathOf.TryGetValue(parentId, out var parentKey))
                {
                    lock (_phone._sync)
                    {
                        _phone._seen[parentKey] = new Seen([.. known.Values], DateTime.UtcNow);
                    }
                }
            }
            if (entry.IsFolder && _phone._pathOf.TryGetValue(parentId, out var key))
            {
                var path = (key.EndsWith('/') ? key : key + "/") + entry.Name;   // la raíz es «almacenamiento/»
                _phone._folders[path] = entry.Id;
                _phone._pathOf[entry.Id] = path;
                _phone._listings.TryAdd(entry.Id, new(StringComparer.OrdinalIgnoreCase));   // recién creada: vacía
            }
        }

        /// <summary>La carpeta ya cambió (se subió, borró o renombró algo): se volverá a mirar.</summary>
        public void Forget(string folderId) => _phone._listings.Remove(folderId);

        /// <summary>
        /// El id de una carpeta (ruta relativa con «/», vacía para la raíz del almacenamiento), o null si
        /// no está. Con <paramref name="create"/>, crea las que falten; la raíz nunca.
        /// </summary>
        public string? Folder(string storageId, string path, bool create)
        {
            _phone._pathOf.TryAdd(storageId, Key(storageId, ""));
            if (path.Length == 0)
            {
                return storageId;
            }

            var key = storageId + "/" + path;
            if (_phone._folders.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var current = storageId;
            var walked = "";
            foreach (var part in path.Split('/'))
            {
                walked = walked.Length == 0 ? part : walked + "/" + part;
                var walkedKey = storageId + "/" + walked;
                if (_phone._folders.TryGetValue(walkedKey, out var id))
                {
                    current = id;
                    continue;
                }
                var entries = List(current);
                if (entries.TryGetValue(part, out var entry))
                {
                    if (!entry.IsFolder)
                    {
                        throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneNotAFolder, walked);
                    }

                    id = entry.Id;
                }
                else if (!create)
                {
                    return null;
                }
                else
                {
                    var parent = current;
                    id = Run(s => s.CreateFolder(parent, part));
                    Forget(parent);
                }
                _phone._folders[walkedKey] = id;
                _phone._pathOf[id] = walkedKey;
                current = id;
            }
            return current;
        }

        /// <summary>Vuelve a coger el teléfono si ya se soltó. False: lo tiene otro, y sin él no se le habla.</summary>
        public bool Retake(TimeSpan timeout)
        {
            if (Volatile.Read(ref _released) == 0)
            {
                return true;
            }

            if (!_phone.Wait(timeout))
            {
                return false;
            }

            Volatile.Write(ref _released, 0);
            return true;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
            {
                return;
            }

            _phone._gate.Release();
            _phone.Released();
        }
    }

    /// <summary>
    /// ¿Está? Solo pregunta al teléfono tras un error que lo dejó en duda: entonces intenta abrirlo,
    /// esperando como mucho <paramref name="wait"/> a que suelte lo que esté haciendo.
    /// </summary>
    public bool Present(string pnpId, TimeSpan wait)
    {
        if (!_gone)
        {
            return true;
        }

        if (!Wait(wait))
        {
            return false;
        }

        try
        {
            Drop();
            CheckStillThere(pnpId);
            return !_gone;
        }
        finally { _gate.Release(); }
    }

    /// <summary>Con el candado cogido: vuelve a abrir el teléfono; si no se puede, no está.</summary>
    private void CheckStillThere(string pnpId)
    {
        try
        {
            Session(pnpId);
            _gone = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _gone = true;
        }
    }

    private IMtpSession Session(string pnpId)
    {
        // Mismo teléfono en otro puerto (u otra conexión): se abre de nuevo.
        if (_session is not null && !string.Equals(_pnpId, pnpId, StringComparison.OrdinalIgnoreCase))
        {
            Drop();
        }

        if (_session is { } open)
        {
            return open;
        }

        var session = connector.Open(pnpId);
        lock (_sync)
        {
            _session = session;
        }

        _pnpId = pnpId;
        return session;
    }

    /// <summary>Cierra la conexión y olvida los ids (solo con el candado cogido).</summary>
    private void Drop()
    {
        IMtpSession? session;
        lock (_sync)
        {
            session = _session;
            _session = null;
        }
        _pnpId = null;
        _folders.Clear();
        _listings.Clear();
        _pathOf.Clear();   // lo visto (_seen) se queda: es la caché del explorador
        if (session is null)
        {
            return;
        }
        // Si ya no está, cerrar lanza: da igual, queda cerrada.
        try
        {
            session.Dispose();
        }
        catch (Exception e) when (e is IOException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            LastCancelError = e;
        }
    }

    /// <summary>Una operación no vuelve: se suelta y el teléfono pasa a «no está» un momento.</summary>
    private void OnHang(IMtpSession session)
    {
        Interlocked.Exchange(ref _hungUntilTicks, (DateTime.UtcNow + HungPause).Ticks);
        try
        {
            session.Cancel();
        }
        catch (Exception e)   // desde un temporizador: nunca puede escapar
        {
            LastCancelError = e;
        }
    }
}
