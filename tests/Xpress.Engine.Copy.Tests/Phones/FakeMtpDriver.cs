using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Tests.Phones;

/// <summary>
/// Un teléfono por MTP de mentira, en memoria, que se porta como uno de verdad:
/// <list type="bullet">
/// <item>el tamaño se declara al abrir y los datos llegan solo en orden, a continuación de lo escrito
/// (sin escribir en una posición) y sin pasar de lo declarado;</item>
/// <item>el objeto solo aparece al confirmarlo (<c>Commit</c>) con todo lo declarado; cancelar hace
/// <c>Revert</c> y el objeto desaparece;</item>
/// <item>renombrar cambia el id del objeto (el driver lo vuelve a buscar);</item>
/// <item>una sola operación a la vez: dos ficheros abiertos a la vez, de subida o de bajada, es un error del engine;</item>
/// <item>lo que se baja sale en orden; mientras, preguntarle qué tiene contesta «ocupado»;</item>
/// <item>se puede quitar el cable a mitad (lo que se estaba subiendo queda como <c>.xpart</c> a medias)
/// o colgar (nada vuelve hasta que se cancela, como <c>IPortableDevice.Cancel</c>);</item>
/// <item>no guarda la fecha del origen: pone la de su reloj.</item>
/// </list>
/// Su raíz es una ruta que no existe en el disco: si el engine la abriera por su cuenta, no vería nada.
/// </summary>
internal sealed class FakeMtpDriver : ITargetDriver, IDriverSource
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, MtpObject> _objects = new(StringComparer.OrdinalIgnoreCase);
    private readonly long _capacity;
    private int _nextId = 1;
    private Upload? _open;
    private Download? _reading;
    private TaskCompletionSource _unhung = Done();
    private volatile bool _plugged = true;
    private volatile bool _hung;

    /// <param name="capacity">Lo que cabe.</param>
    /// <param name="root">Su raíz; por defecto una ruta que no existe. Un teléfono de verdad trae <c>mtp://serie/almacén/</c>.</param>
    public FakeMtpDriver(long capacity = 1L << 40, string? root = null)
    {
        _capacity = capacity;
        Root = root ?? Path.Combine(Path.GetTempPath(), "xpress-mtp-" + Guid.NewGuid().ToString("N")[..8]);
    }

    /// <summary>
    /// Cuántas veces más abrir un parcial dice que el teléfono no está (0x80070141 traducido por el driver)
    /// aunque <see cref="RootExists"/> siga siendo true: un teléfono que se desconecta y reconecta.
    /// </summary>
    public int GoneOnOpen;

    public string Root { get; }

    public DriverAbilities Can { get; init; } = new() { OneThingAtATime = true };

    // ───────── lo que miran las pruebas ─────────

    /// <summary>Errores del engine contra las reglas de MTP (escribir fuera de orden, dos subidas a la vez…).</summary>
    public List<string> Violations { get; } = [];

    /// <summary>Cuántas veces cambió el id de un objeto al renombrarlo.</summary>
    public int IdChanges { get; private set; }

    /// <summary>Cuántas subidas se descartaron con <c>Revert</c>.</summary>
    public int Reverts { get; private set; }

    /// <summary>Rutas que <see cref="Stat"/> no encuentra, como si las hubieran borrado del teléfono.</summary>
    public Func<string, bool>? Lost { get; set; }

    /// <summary>Se llama al empezar cada escritura (ruta del parcial, bytes ya escritos): para cortar en un momento exacto.</summary>
    public Action<string, long>? BeforeWrite { get; set; }

    /// <summary>Se llama al empezar cada lectura (ruta, bytes ya leídos).</summary>
    public Action<string, long>? BeforeRead { get; set; }

    /// <summary>Cuántas veces se abrió cada fichero para leerlo.</summary>
    public ConcurrentDictionary<string, int> Opened { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lo tiene otro programa: a todo lo que se le pregunta contesta «ocupado».</summary>
    public volatile bool Busy;

    /// <summary>Se llama antes de contestar «ocupado»: para actuar justo mientras se le pregunta.</summary>
    public Action? BeforeBusy { get; set; }

    /// <summary>Al preguntarle por esta ruta falla, sin más.</summary>
    public string? Broken { get; set; }

    /// <summary>Cuántas veces contestó «ocupado» al preguntarle qué tiene.</summary>
    public int BusyAnswers => Volatile.Read(ref _busyAnswers);

    private int _busyAnswers;

    /// <summary>Pone un fichero en el teléfono.</summary>
    public void Put(string path, byte[] data)
    {
        lock (_sync)
        {
            _objects[path] = new MtpObject(_nextId++, data, _date);
        }
    }

    private static readonly DateTime _date = new(2024, 3, 9, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Los ficheros completos del teléfono, sin la marca: ruta → contenido.</summary>
    public IReadOnlyDictionary<string, byte[]> Files
    {
        get
        {
            lock (_sync)
            {
                return _objects.Where(o => o.Key != Paths.SessionMarker).ToDictionary(o => o.Key, o => o.Value.Data, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public bool HasMarker
    {
        get
        {
            lock (_sync)
            {
                return _objects.ContainsKey(Paths.SessionMarker);
            }
        }
    }

    /// <summary>Quita el cable: lo que se estaba subiendo falla y su parcial queda a medias en el teléfono.</summary>
    public void Unplug()
    {
        lock (_sync)
        {
            _plugged = false;
            if (_open is { } upload)
            {
                // Hay teléfonos que dejan el objeto a medias: por eso se escribe en .xpart.
                _objects[upload.Path] = new MtpObject(_nextId++, upload.Data.ToArray(), DateTime.UtcNow);
                upload.Lost = true;
                _open = null;
            }
        }
    }

    public void Plug() => _plugged = true;

    /// <summary>El teléfono deja de contestar: las escrituras no vuelven hasta que se cancelan.</summary>
    public void Hang()
    {
        lock (_sync)
        {
            _unhung = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _hung = true;
        }
    }

    public void Unhang()
    {
        TaskCompletionSource wake;
        lock (_sync)
        {
            _hung = false;
            wake = _unhung;
        }
        wake.TrySetResult();   // fuera del candado
    }

    // ───────── ITargetDriver ─────────

    /// <summary>Colgado, no contesta: la sonda espera (el engine la abandona por plazo).</summary>
    public bool RootExists()
    {
        Task wait;
        lock (_sync)
        {
            wait = _hung ? _unhung.Task : Task.CompletedTask;
        }

        wait.Wait(TimeSpan.FromSeconds(30));
        return _plugged && !_hung;
    }

    public bool Responds() => RootExists();

    public long? FreeSpace()
    {
        lock (_sync)
        {
            return _capacity - _objects.Values.Sum(o => (long)o.Data.Length);
        }
    }

    public IReadOnlyList<DriverFile?> Stat(IReadOnlyList<string> paths)
    {
        EnsurePlugged();
        lock (_sync)
        {
            return [.. paths.Select(p => Lost?.Invoke(Check(p)) != true && _objects.TryGetValue(Check(p), out var o) ? new DriverFile(o.Data.Length, o.Date) : (DriverFile?)null)];
        }
    }

    public IDriverPart Start(DriverWrite write, Action<string> left)
    {
        EnsurePlugged();
        if (Volatile.Read(ref GoneOnOpen) > 0 && Interlocked.Decrement(ref GoneOnOpen) >= 0)
        {
            throw new ReasonException(ReasonCode.TargetDisconnected);
        }

        var partial = PartNames.Fixed(Check(write.Path));
        lock (_sync)
        {
            if (_reading is not null)
            {
                Violations.Add($"Se sube {partial} mientras se lee {_reading.Path}");
            }

            if (_open is not null)
            {
                Violations.Add($"Dos subidas a la vez: {_open.Path} y {partial}");
            }

            _objects.Remove(partial);   // el de un intento anterior se reemplaza
            var upload = new Upload(this, Check(write.Path), partial, write);
            _open = upload;
            return upload;
        }
    }

    public bool DeletePart(string path)
    {
        if (!RootExists())
        {
            return false;
        }

        lock (_sync)
        {
            _objects.Remove(Check(path));
        }

        return true;
    }

    /// <summary>Ocupado por otro programa (Windows recién conectado, 0x800700AA): no deja leer la marca.</summary>
    public volatile bool MarkerBusy;

    /// <summary>Le borran la marca.</summary>
    public void LoseMarker()
    {
        lock (_sync)
        {
            _objects.Remove(Paths.SessionMarker);
        }
    }

    public bool TryReadMarker(out Guid? marker)
    {
        marker = null;
        if (!RootExists() || MarkerBusy)
        {
            return false;
        }

        lock (_sync)
        {
            marker = _objects.TryGetValue(Paths.SessionMarker, out var o) && Guid.TryParse(System.Text.Encoding.UTF8.GetString(o.Data), out var id) ? id : null;
        }

        return true;
    }

    public void WriteMarker(Guid sessionId)
    {
        EnsurePlugged();
        lock (_sync)
        {
            _objects[Paths.SessionMarker] = new MtpObject(_nextId++, System.Text.Encoding.UTF8.GetBytes(sessionId.ToString("D")), DateTime.UtcNow);
        }
    }

    // ───────── leer de él ─────────

    public IDriverSource Source => this;

    public DriverEntry? Find(string path)
    {
        lock (_sync)
        {
            EnsureFree();
            Break(path);
            return path.Length == 0 ? new DriverEntry("", true, 0, null)
                : _objects.TryGetValue(Check(path), out var o) ? new DriverEntry(path, false, o.Data.Length, o.Date)
                : _objects.Keys.Any(k => k.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)) ? new DriverEntry(path, true, 0, null) : null;
        }
    }

    public IReadOnlyList<DriverEntry> Inside(string folder, Func<DriverEntry, bool> wants, Action<string, Exception> unread)
    {
        lock (_sync)
        {
            EnsureFree();
            Break(folder + "/");
            var root = folder.Length == 0 ? "" : folder + "/";
            var inside = _objects.Where(o => o.Key.StartsWith(root, StringComparison.OrdinalIgnoreCase)).ToList();
            var folders = inside.SelectMany(o => FoldersOf(o.Key)).Where(f => f.Length > root.Length).Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(f => new DriverEntry(f, true, 0, null)).ToList();
            var refused = folders.Where(f => !wants(f)).Select(f => f.Path + "/").ToList();
            return [.. folders.Concat(inside.Select(o => new DriverEntry(o.Key, false, o.Value.Data.Length, o.Value.Date)).Where(wants))
                .Where(e => !refused.Any(r => (e.Path + "/").StartsWith(r, StringComparison.OrdinalIgnoreCase)))];
        }

        static IEnumerable<string> FoldersOf(string path)
        {
            for (var at = path.IndexOf('/', StringComparison.Ordinal); at > 0; at = path.IndexOf('/', at + 1))
            {
                yield return path[..at];
            }
        }
    }

    public IDriverReading Open(string path)
    {
        lock (_sync)
        {
            EnsurePlugged();
            if (_open is not null || _reading is not null)
            {
                Violations.Add($"Se lee {path} mientras está con {_open?.Path ?? _reading?.Path}");
            }

            if (!_objects.TryGetValue(Check(path), out var o))
            {
                throw new FileNotFoundException(null, path);
            }

            Opened.AddOrUpdate(path, 1, (_, times) => times + 1);
            return _reading = new Download(this, path, o);
        }
    }

    private void Break(string path)
    {
        if (path == Broken)
        {
            throw new IOException("MTP: error 0x80042009");
        }
    }

    /// <summary>Con el candado: con un fichero abierto, o en manos de otro, no contesta.</summary>
    private void EnsureFree()
    {
        if (!_plugged)
        {
            throw new ReasonException(ReasonCode.TargetDisconnected);
        }

        if (Busy || _open is not null || _reading is not null)
        {
            BeforeBusy?.Invoke();
            Interlocked.Increment(ref _busyAnswers);
            throw new ReasonException(ReasonCode.DeviceBusy);
        }
    }

    // ───────── por dentro ─────────

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource();
        done.SetResult();
        return done;
    }

    private void EnsurePlugged()
    {
        if (!_plugged)
        {
            throw new IOException("MTP: el dispositivo no está conectado.");
        }
    }

    /// <summary>Las rutas llegan relativas y con «/»: nunca absolutas, con «\» ni con «..».</summary>
    private string Check(string path)
    {
        if (Path.IsPathRooted(path) || path.Contains('\\') || path.Split('/').Contains(".."))
        {
            lock (_sync)
            {
                Violations.Add($"Ruta no válida para el driver: {path}");
            }
        }

        return path;
    }

    private async Task WaitWhileHungAsync(CancellationToken ct)
    {
        Task wait;
        lock (_sync)
        {
            wait = _hung ? _unhung.Task : Task.CompletedTask;
        }
        // Colgado: no vuelve hasta que se cancela (o el teléfono contesta otra vez).
        await wait.WaitAsync(ct).ConfigureAwait(false);
    }

    private sealed record MtpObject(int Id, byte[] Data, DateTime Date);

    /// <summary>Un fichero que se está bajando.</summary>
    private sealed class Download(FakeMtpDriver device, string path, MtpObject o) : IDriverReading
    {
        private long _at;

        public string Path => path;

        public DriverFile Look()
        {
            device.EnsurePlugged();
            lock (device._sync)
            {
                return device._objects.TryGetValue(path, out var now) ? new DriverFile(now.Data.Length, now.Date) : throw new FileNotFoundException(null, path);
            }
        }

        public int Read(Memory<byte> into, long offset)
        {
            device.BeforeRead?.Invoke(path, offset);
            Task wait;
            lock (device._sync)
            {
                wait = device._hung ? device._unhung.Task : Task.CompletedTask;
            }

            wait.Wait(TimeSpan.FromSeconds(30));
            device.EnsurePlugged();
            lock (device._sync)
            {
                if (offset != _at)
                {
                    device.Violations.Add($"Lectura fuera de orden en {path}: {offset} tras {_at}");
                }

                var piece = o.Data.AsMemory((int)offset, (int)Math.Min(into.Length, o.Data.Length - offset));
                piece.CopyTo(into);
                _at = offset + piece.Length;
                return piece.Length;
            }
        }

        public void Dispose()
        {
            lock (device._sync)
            {
                if (ReferenceEquals(device._reading, this))
                {
                    device._reading = null;
                }
            }
        }
    }

    /// <summary>Una subida en curso: <c>SendObjectInfo</c> con el tamaño y después los datos, en orden.</summary>
    private sealed class Upload(FakeMtpDriver device, string final, string partial, DriverWrite write) : IDriverPart
    {
        public MemoryStream Data { get; } = new();
        public bool Lost { get; set; }
        private bool _closed;

        public string Path => partial;

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel)
        {
            device.BeforeWrite?.Invoke(partial, Data.Length);
            await device.WaitWhileHungAsync(cancel).ConfigureAwait(false);
            await Task.Yield();   // como un cable: nunca termina en el mismo hilo
            lock (device._sync)
            {
                if (Lost || !device._plugged)
                {
                    throw new IOException("MTP: el dispositivo no está conectado.");
                }

                if (_closed)
                {
                    device.Violations.Add($"Escritura en una subida cerrada: {partial}");
                    return;
                }
                if (offset != Data.Length)
                {
                    device.Violations.Add($"Escritura fuera de orden en {partial}: {offset} tras {Data.Length}");
                }

                if (Data.Length + data.Length > write.Length)
                {
                    device.Violations.Add($"Más datos de los declarados en {partial}");
                }

                Data.Write(data.Span);
            }
        }

        public async ValueTask CompleteAsync()
        {
            await device.WaitWhileHungAsync(CancellationToken.None).ConfigureAwait(false);
            lock (device._sync)
            {
                if (Lost || !device._plugged)
                {
                    throw new IOException("MTP: el dispositivo no está conectado.");
                }

                Close();
                if (Data.Length != write.Length)
                {
                    // MTP no confirma un objeto incompleto: se descarta.
                    device.Reverts++;
                    throw new ReasonException(ReasonCode.IncompleteWrite);
                }
                // Commit: el objeto aparece como .xpart, con la fecha del teléfono.
                var id = device._nextId++;
                device._objects[partial] = new MtpObject(id, Data.ToArray(), DateTime.UtcNow);
                // Renombrar: el teléfono le da otro id; el driver lo vuelve a buscar por su nombre.
                var renamed = device._objects[partial] with { Id = device._nextId++ };
                device._objects.Remove(partial);
                device._objects[final] = renamed;
                if (renamed.Id != id)
                {
                    device.IdChanges++;
                }
            }
        }

        public ValueTask<bool> AbortAsync()
        {
            lock (device._sync)
            {
                if (Lost || !device._plugged)
                {
                    return ValueTask.FromResult(false);   // se borrará al volver
                }

                if (!_closed)
                {
                    device.Reverts++;   // Revert: el teléfono descarta el objeto
                }

                Close();
                device._objects.Remove(partial);
                return ValueTask.FromResult(true);
            }
        }

        private void Close()
        {
            _closed = true;
            if (ReferenceEquals(device._open, this))
            {
                device._open = null;
            }
        }
    }
}
