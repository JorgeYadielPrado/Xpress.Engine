using Xpress.Engine.Devices.Phones;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// Un teléfono por MTP de mentira a nivel de WPD, en memoria, que se porta como uno de verdad:
/// <list type="bullet">
/// <item>una subida declara su tamaño y recibe los datos en orden; el objeto solo aparece al
/// confirmarla con todo lo declarado; <c>Revert</c> lo descarta;</item>
/// <item>renombrar le cambia el id al objeto;</item>
/// <item>una descarga da los datos en orden, y hasta cerrarla el teléfono es suyo;</item>
/// <item>una operación a la vez: dos llamadas a la vez es un error del driver;</item>
/// <item>se puede quitar el cable (lo que se subía queda a medias en el teléfono) o colgar (la
/// escritura no vuelve hasta <c>Cancel</c>);</item>
/// <item>no guarda la fecha del origen.</item>
/// </list>
/// </summary>
internal sealed class FakeMtpPhone : IWpd, IMtpConnector
{
    public const string PnpId = @"\\?\usb#vid_04e8&pid_6860#r58n123";
    public const string StorageId = "s10001";
    public const string Root = "mtp://R58N123/%7Bstorage-int%7D/";

    private readonly Lock _sync = new();
    private readonly Dictionary<string, Obj> _objects = new(StringComparer.Ordinal);
    private int _nextId = 1;
    private int _inCall;
    private volatile bool _plugged = true;
    private ManualResetEventSlim? _hang;

    public FakeMtpPhone() => _objects[StorageId] = new Obj(StorageId, "", "Interno", true, []);

    /// <summary>Errores del driver contra las reglas de MTP.</summary>
    public List<string> Violations { get; } = [];

    public int Reverts { get; private set; }

    /// <summary>Veces que se le preguntó por sus datos (la lista) mientras subía un fichero.</summary>
    public int ReadsWhileBusy { get; private set; }

    /// <summary>Cuántas veces más fallará un listado con un error de WPD (COM), no de E/S.</summary>
    public int ComListFailures { get; set; }

    /// <summary>Cuántas veces crear una carpeta falla con un error de WPD.</summary>
    public int ComCreateFailures { get; set; }

    /// <summary>Crear una carpeta «funciona» pero no queda (algunos teléfonos la quitan al momento).</summary>
    public bool FoldersVanish { get; set; }

    private int _folderLists;

    /// <summary>Veces que se le preguntó qué hay en una carpeta que no es la raíz del almacenamiento.</summary>
    public int FolderLists => Volatile.Read(ref _folderLists);

    /// <summary>Lo que tarda en contestar qué hay en una carpeta (un teléfono real tarda).</summary>
    public TimeSpan ListDelay { get; set; }

    /// <summary>Cuántas veces más contestará «ocupado» al renombrar (otro programa usándolo).</summary>
    public int BusyRenames { get; set; }

    /// <summary>Cuántas veces más contestará «ocupado» al empezar una subida.</summary>
    public int BusyCreates { get; set; }

    /// <summary>Cuántas veces más contestará «ocupado» al borrar.</summary>
    public int BusyDeletes { get; set; }

    /// <summary>Las próximas veces que se mire una carpeta contesta «ocupado».</summary>
    public int BusyReads { get; set; }

    /// <summary>Como algunos teléfonos: no borra una carpeta con cosas dentro (contesta S_FALSE).</summary>
    public bool NoRecursiveDelete { get; set; }

    /// <summary>Contesta S_FALSE a todo borrado: dice que no y no borra nada.</summary>
    public bool RefusesDeletes { get; set; }

    /// <summary>Tantos borrados que el teléfono da por buenos sin borrar nada (luego, normal).</summary>
    public int IgnoredDeletes { get; set; }

    /// <summary>El «ocupado» de WPD (ERROR_BUSY).</summary>
    public static IOException Busy() => new("Ya se está usando el recurso solicitado. (0x800700AA)", unchecked((int)0x800700AA));
    public int IdChanges { get; private set; }

    /// <summary>Cuántas carpetas ha creado el teléfono.</summary>
    public int FoldersMade => Volatile.Read(ref _foldersMade);
    private int _foldersMade;

    /// <summary>Antes de cada escritura (ruta del objeto, bytes ya escritos): para cortar en un momento exacto.</summary>
    public Action<string, long>? BeforeWrite { get; set; }

    /// <summary>Antes de cada lectura (nombre, bytes ya leídos).</summary>
    public Action<string, long>? BeforeRead { get; set; }

    /// <summary>Lo que se está leyendo.</summary>
    private Download? _reading;

    /// <summary>¿Hay un fichero abierto para leer?</summary>
    public bool IsReading
    {
        get
        {
            lock (_sync)
            {
                return _reading is not null;
            }
        }
    }

    /// <summary>Los ficheros completos (sin la marca), por ruta.</summary>
    public Dictionary<string, byte[]> Files
    {
        get
        {
            lock (_sync)
            {
                return _objects.Values.Where(o => !o.IsFolder && o.Name != ".xpress-session" && o.Committed)
                    .ToDictionary(PathOf, o => o.Data.ToArray(), StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public bool HasMarker
    {
        get
        {
            lock (_sync)
            {
                return _objects.Values.Any(o => o.Name == ".xpress-session" && o.Parent == StorageId);
            }
        }
    }

    /// <summary>Pone un fichero ya existente en el teléfono.</summary>
    public void Put(string path, byte[] data)
    {
        lock (_sync)
        {
            var parent = StorageId;
            var parts = path.Split('/');
            foreach (var folder in parts[..^1])
            {
                parent = _objects.Values.FirstOrDefault(o => o.Parent == parent && o.Name == folder)?.Id
                    ?? Add(parent, folder, true, []).Id;
            }

            Add(parent, parts[^1], false, data);
        }
    }

    public void Unplug()
    {
        lock (_sync)
        {
            _plugged = false;
            // Lo que se estaba subiendo se queda a medias (hay teléfonos así).
            foreach (var o in _objects.Values.Where(o => o.Upload is not null))
            {
                o.Committed = true;
                o.Upload = null;
            }
        }
    }

    public void Plug() => _plugged = true;

    public void Hang()
    {
        lock (_sync)
        {
            _hang = new ManualResetEventSlim();
        }
    }

    // ───────── IWpd: la lista ─────────

    IReadOnlyList<string> IWpd.Devices() => _plugged ? [PnpId] : [];

    WpdDevice IWpd.Read(string pnpId)
    {
        // Como el Redmi: abrirlo mientras sube un fichero contesta «ocupado».
        lock (_sync)
        {
            if (_objects.Values.Any(o => o.Upload is not null) || _reading is not null || _inCall > 0)
            {
                ReadsWhileBusy++;
                throw Busy();
            }
        }

        return new("MTP: 1.00", "R58N123", "samsung", "SM-G991B", "Galaxy S21",
            [new WpdStorage(StorageId, "{storage-int}", "Interno", null, 1L << 40, 1L << 39)]);
    }

    // ───────── IMtpConnector ─────────

    public IMtpSession Open(string pnpId)
    {
        if (!_plugged)
        {
            throw new IOException("WPD: el dispositivo no está conectado.");
        }

        Interlocked.Increment(ref _opened);
        Interlocked.Increment(ref _open);
        return new Session(this);
    }

    private int _opened, _open;

    /// <summary>Veces que se abrió una conexión.</summary>
    public int Opened => Volatile.Read(ref _opened);

    /// <summary>Conexiones abiertas ahora.</summary>
    public int OpenNow => Volatile.Read(ref _open);

    private Obj Add(string parent, string name, bool folder, byte[] data)
    {
        var o = new Obj("o" + _nextId++, parent, name, folder, data) { Committed = true };
        _objects[o.Id] = o;
        return o;
    }

    private string PathOf(Obj o)
    {
        var parts = new List<string>();
        for (var x = o; x.Id != StorageId; x = _objects[x.Parent])
        {
            parts.Insert(0, x.Name);
        }

        return string.Join('/', parts);
    }

    private sealed class Obj(string id, string parent, string name, bool folder, byte[] data)
    {
        public string Id { get; set; } = id;
        public string Parent { get; set; } = parent;
        public string Name { get; set; } = name;
        public bool IsFolder { get; } = folder;
        public MemoryStream Data { get; } = CopyOf(data);
        public DateTime Date { get; } = new(2024, 3, 9, 12, 0, 0, DateTimeKind.Utc);
        public bool Committed { get; set; }
        public Upload? Upload { get; set; }

        private static MemoryStream CopyOf(byte[] bytes)
        {
            var copy = new MemoryStream();
            copy.Write(bytes);
            return copy;
        }
    }

    private sealed class Session(FakeMtpPhone phone) : IMtpSession
    {
        private bool _closed;

        public IReadOnlyList<MtpEntry> Children(string parentId, Action beat) => Call(() =>
        {
            NotReading("mirar una carpeta");
            // Un teléfono real tarda en listar: mientras, está ocupado (con el candado del falso cogido).
            if (phone.ListDelay > TimeSpan.Zero)
            {
                Thread.Sleep(phone.ListDelay);
            }

            if (phone.BusyReads > 0)
            {
                phone.BusyReads--;
                throw Busy();
            }
            if (parentId != StorageId)
            {
                Interlocked.Increment(ref phone._folderLists);
            }

            if (phone.ComListFailures > 0)
            {
                phone.ComListFailures--;
                throw new System.Runtime.InteropServices.COMException("WPD: error al listar", unchecked((int)0x8004100E));
            }
            return (IReadOnlyList<MtpEntry>)phone._objects.Values.Where(o => o.Parent == parentId && o.Committed)
                .Select(o => { beat(); return EntryOf(o); }).ToList();
        });

        public MtpEntry? Entry(string objectId) => Call(() =>
            phone._objects.TryGetValue(objectId, out var o) && o.Committed
                ? EntryOf(o)
                : null);

        private static MtpEntry EntryOf(Obj o) => new(o.Id, o.Name, o.IsFolder, o.IsFolder ? 0 : o.Data.Length, o.Date);

        private void NotReading(string what)
        {
            if (phone._reading is { } reading)
            {
                phone.Violations.Add($"{what} mientras se lee {reading.Name}");
            }
        }

        public IMtpDownload OpenFile(string objectId) => Call(() =>
        {
            NotReading("abrir otro");
            if (phone._objects.Values.Any(o => o.Upload is not null))
            {
                phone.Violations.Add("Leer mientras se sube");
            }

            return (IMtpDownload)(phone._reading = new Download(phone, phone._objects[objectId]));
        });

        public string CreateFolder(string parentId, string name) => Call(() =>
        {
            NotReading("crear una carpeta");
            if (phone.ComCreateFailures > 0)
            {
                phone.ComCreateFailures--;
                throw new System.Runtime.InteropServices.COMException("WPD: error al crear", unchecked((int)0x80042009));
            }
            var made = phone.Add(parentId, name, true, []);
            Interlocked.Increment(ref phone._foldersMade);
            if (phone.FoldersVanish)
            {
                phone._objects.Remove(made.Id);
            }

            return made.Id;
        });

        public IMtpUpload CreateFile(string parentId, string name, long length, DateTime lastWriteUtc) => Call(() =>
        {
            NotReading("subir");
            if (phone.BusyCreates > 0 && name != ".xpress-session")
            {
                phone.BusyCreates--;
                throw Busy();
            }
            if (phone._objects.Values.Any(o => o.Upload is not null))
            {
                phone.Violations.Add($"Dos subidas a la vez: {name}");
            }

            var o = new Obj("o" + phone._nextId++, parentId, name, false, []);
            var upload = new Upload(phone, o, length);
            o.Upload = upload;
            phone._objects[o.Id] = o;
            return (IMtpUpload)upload;
        });

        public void Rename(string objectId, string name) => Call(() =>
        {
            NotReading("renombrar");
            if (phone.BusyRenames > 0)
            {
                phone.BusyRenames--;
                throw Busy();
            }
            var o = phone._objects[objectId];
            phone._objects.Remove(objectId);
            o.Name = name;
            o.Id = "o" + phone._nextId++;   // el teléfono le da otro id
            phone._objects[o.Id] = o;
            foreach (var child in phone._objects.Values.Where(c => c.Parent == objectId))
            {
                child.Parent = o.Id;   // lo de dentro sigue dentro
            }

            phone.IdChanges++;
            return true;
        });

        // Como DeleteWithRecursion: una carpeta se va con todo lo de dentro.
        public void Delete(string objectId) => Call(() =>
        {
            NotReading("borrar");
            if (phone.BusyDeletes > 0)
            {
                phone.BusyDeletes--;
                throw Busy();
            }
            if (!phone._objects.ContainsKey(objectId))
            {
                throw new IOException($"WPD: no existe {objectId}.");
            }

            if (phone.IgnoredDeletes > 0)
            {
                phone.IgnoredDeletes--;
                return true;
            }
            if (phone.RefusesDeletes || phone.NoRecursiveDelete && phone._objects.Values.Any(o => o.Parent == objectId))
            {
                throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneDeleteRefusedItem);   // lo que da WindowsMtp con S_FALSE
            }

            var gone = new Queue<string>([objectId]);
            while (gone.TryDequeue(out var id))
            {
                phone._objects.Remove(id);
                foreach (var child in phone._objects.Values.Where(o => o.Parent == id).Select(o => o.Id).ToList())
                {
                    gone.Enqueue(child);
                }
            }
            return true;
        });

        public byte[] Read(string objectId, int max) => Call(() => phone._objects[objectId].Data.ToArray().Take(max).ToArray());

        public void Cancel()
        {
            ManualResetEventSlim? hang;
            lock (phone._sync)
            {
                hang = phone._hang;
                phone._hang = null;
            }
            hang?.Set();
        }

        public void Dispose()
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            Interlocked.Decrement(ref phone._open);
        }

        private T Call<T>(Func<T> operation)
        {
            if (Interlocked.Increment(ref phone._inCall) > 1)
            {
                lock (phone._sync)
                {
                    phone.Violations.Add("Dos operaciones a la vez");
                }
            }

            try
            {
                lock (phone._sync)
                {
                    if (_closed)
                    {
                        throw new InvalidOperationException("WPD: sesión cerrada.");
                    }

                    if (!phone._plugged)
                    {
                        throw new IOException("WPD: el dispositivo no está conectado.");
                    }

                    return operation();
                }
            }
            finally { Interlocked.Decrement(ref phone._inCall); }
        }
    }

    private sealed class Download(FakeMtpPhone phone, Obj obj) : IMtpDownload
    {
        private int _at;

        public string Name => obj.Name;

        public int OptimalBufferSize => 48 * 1024;

        public int Read(Span<byte> into)
        {
            phone.BeforeRead?.Invoke(obj.Name, _at);
            ManualResetEventSlim? hang;
            lock (phone._sync)
            {
                hang = phone._hang;
            }

            if (hang is not null)
            {
                hang.Wait(TimeSpan.FromSeconds(30));
                throw new IOException("WPD: operación cancelada.");
            }

            lock (phone._sync)
            {
                if (!phone._plugged)
                {
                    throw new IOException("WPD: el dispositivo no está conectado.");
                }

                if (phone._reading != this)
                {
                    phone.Violations.Add($"Leer {obj.Name} ya cerrado");
                }

                var got = obj.Data.GetBuffer().AsSpan(_at, Math.Min(into.Length, (int)obj.Data.Length - _at));
                got.CopyTo(into);
                _at += got.Length;
                return got.Length;
            }
        }

        public void Dispose()
        {
            lock (phone._sync)
            {
                if (phone._reading == this)
                {
                    phone._reading = null;
                }
            }
        }
    }

    private sealed class Upload(FakeMtpPhone phone, Obj obj, long declared) : IMtpUpload
    {
        public int OptimalBufferSize => 48 * 1024;

        public void Write(ReadOnlySpan<byte> data)
        {
            phone.BeforeWrite?.Invoke(obj.Name, obj.Data.Length);
            ManualResetEventSlim? hang;
            lock (phone._sync)
            {
                hang = phone._hang;
            }

            if (hang is not null)
            {
                hang.Wait(TimeSpan.FromSeconds(30));   // colgado hasta que se cancela
                throw new IOException("WPD: operación cancelada.");   // como E_ABORT de WPD
            }
            lock (phone._sync)
            {
                if (!phone._plugged || obj.Upload != this)
                {
                    throw new IOException("WPD: el dispositivo no está conectado.");
                }

                if (obj.Data.Length + data.Length > declared)
                {
                    phone.Violations.Add($"Más datos de los declarados en {obj.Name}");
                }

                obj.Data.Write(data);
            }
        }

        public void Commit()
        {
            lock (phone._sync)
            {
                if (!phone._plugged)
                {
                    throw new IOException("WPD: el dispositivo no está conectado.");
                }

                if (obj.Data.Length != declared)
                {
                    throw new IOException("WPD: tamaño distinto del declarado.");
                }

                obj.Committed = true;
                obj.Upload = null;
            }
        }

        public void Revert()
        {
            lock (phone._sync)
            {
                if (!phone._plugged)
                {
                    throw new IOException("WPD: el dispositivo no está conectado.");
                }

                phone.Reverts++;
                phone._objects.Remove(obj.Id);
                obj.Upload = null;
            }
        }

        public void Dispose() { }
    }
}
