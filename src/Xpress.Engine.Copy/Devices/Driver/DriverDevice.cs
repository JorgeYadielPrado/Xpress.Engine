namespace Xpress.Engine.Copy;

/// <summary>
/// Un aparato al que se le habla con un <see cref="ITargetDriver"/>. Traduce las rutas enteras del motor
/// a las de dentro del driver, y lo que contesta a lo que el motor entiende.
/// </summary>
internal sealed class DriverDevice(ITargetDriver driver, DeviceData data, IDeviceErrors system) : IDevice, IDeviceProbe, IDeviceMarker, IDeviceFiles, IDeviceErrors
{
    public DeviceData Data { get; } = data;
    public string Root { get; } = DevicePath.Root(driver.Root);
    public ReadMode Read => driver.Can.OneThingAtATime ? ReadMode.Isolated : ReadMode.Shared;
    public DeviceAbilities Can { get; } = new()
    {
        IsFolder = false,
        Unbuffered = driver.Can.Unbuffered,
        StopsMidFile = !driver.Can.OneThingAtATime,
        OnlyIsolated = driver.Can.OneThingAtATime,
        ComesBack = driver.Can.ComesBack,
        ReadsFromAnyByte = driver.Can.ReadsFromAnyByte,
    };

    public IDeviceProbe Presence => this;
    public IDeviceMarker Marker => this;
    public IDeviceFiles Files => this;
    public IDeviceErrors Errors => this;
    public IDeviceReader Reader { get; } = new DriverReader(driver);
    public IDeviceWriter Writer { get; } = new DriverWriter(driver);
    public IDeviceTree? Tree { get; } = driver.Tree is { } tree ? new DriverDeviceTree(driver, tree) : null;

    /// <summary>Su dirección es suya: si volviera en otra, traería otro driver.</summary>
    public void IsNowAt(string root)
    {
    }

    /// <summary>La ruta de dentro, como la entiende el driver.</summary>
    public static string Inside(string root, string path) =>
        Paths.Comparer.Equals(DevicePath.Root(root), DevicePath.Root(path)) ? "" : DevicePath.Relative(DevicePath.Root(root), path).Replace(Path.DirectorySeparatorChar, '/');

    // ───────── si está ─────────

    public bool RootExists(string root) => driver.RootExists();

    public bool Responds(string root) => driver.Responds();

    public long? FreeSpace(string root) => driver.FreeSpace();

    // ───────── su marca ─────────

    MarkerSeen IDeviceMarker.Look(string root) => driver.TryReadMarker(out var session) ? new MarkerSeen(true, session) : new MarkerSeen(false, null);

    public DateTimeOffset? WrittenAt(string root) => driver.MarkerWrittenUtc();

    public void Write(string root, Guid session, string? alias, string? note) => driver.WriteMarker(session);

    /// <summary>En él solo cabe la sesión.</summary>
    public DeviceNote? Note(string root) => null;

    // ───────── lo que tiene ─────────

    FileSeen? IDeviceFiles.Look(string path)
    {
        try
        {
            return Ask(path) is { } seen ? new FileSeen(seen.Length, seen.LastWriteUtc, DateMayLie: !driver.Can.KeepsDate) : null;
        }
        catch (IOException)
        {
            return null;   // no se deja mirar
        }
    }

    public bool MayBeThere(string path)
    {
        try
        {
            return Ask(path) is not null;
        }
        catch (IOException)
        {
            return true;   // no se sabe
        }
    }

    private DriverFile? Ask(string path) => driver.Stat([Inside(Root, path)])[0];

    /// <summary>Solo se pregunta para leer de un disco en vez de otro, y eso con él no se hace.</summary>
    public bool FolderExists(string path) => false;

    /// <summary>Al completar un fichero ya quedó guardado en él.</summary>
    public void Secure(string path)
    {
    }

    public bool IsAlso(string path, string other) => false;

    /// <summary>Quien le habla es este: no hay que volver a conocerlo.</summary>
    public bool Speaks(ITargetDriver other) => ReferenceEquals(driver, other);

    // ───────── sus errores ─────────

    public DeviceFault Of(Exception error) => error is not ReasonException reason ? system.Of(error) : reason.Code switch
    {
        ReasonCode.DeviceBusy => new(FaultKind.Busy, reason.Code),
        ReasonCode.TargetDisconnected => new(FaultKind.Gone, reason.Code),
        ReasonCode.DiskFull or ReasonCode.FileTooLarge or ReasonCode.InvalidName or ReasonCode.PathTooLong => new(FaultKind.Permanent, reason.Code),
        _ => new(FaultKind.Other, reason.Code),
    };
}

/// <summary>Leer con un driver. Si ya no atiende, lo que no está es el origen: el destino no tiene la culpa.</summary>
internal sealed class DriverReader(ITargetDriver driver) : IDeviceReader
{
    private IDriverSource Source => driver.Source ?? throw new NotSupportedException();

    private string In(string path) => DriverDevice.Inside(driver.Root, path);

    public SourceSeen? Look(string path) => Said(() => Source.Find(In(path)) is not { } entry ? (SourceSeen?)null
        : entry.IsFolder ? new SourceSeen(true) : new SourceSeen(false, new FileSeen(entry.Length, entry.LastWriteUtc)));

    /// <summary>Él no sabe de ocultos: lo es lo que empieza por un punto, como en su propio explorador.</summary>
    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter filter, Action<string, Exception> unread) => Said(() => Source.Inside(In(folder), entry =>
    {
        var hidden = Paths.HasDotName(entry.Path) ? FileAttributes.Hidden : 0;
        return entry.IsFolder ? filter.IncludeFolder(Out(entry.Path), FileAttributes.Directory | hidden) : filter.IncludeFile(Out(entry.Path), hidden, entry.Length);
    }, (path, why) =>
    {
        if (look == TreeLook.EverythingOrFail)
        {
            throw why;
        }

        unread(Out(path), why);
    })).Where(e => !e.IsFolder).Select(e => new FoundFile(Out(e.Path), e.Length, e.LastWriteUtc));

    public IOpenFile Open(string path) => new OpenFile(Said(() => Source.Open(In(path))));

    private string Out(string relative) => DevicePath.Join(driver.Root, relative);

    private static T Said<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (ReasonException e) when (e.Code == ReasonCode.TargetDisconnected)
        {
            throw new ReasonException(ReasonCode.SourceDisconnected);
        }
    }

    private sealed class OpenFile(IDriverReading reading) : IOpenFile
    {
        public FileSeen Look() => Said(reading.Look) is var file ? new FileSeen(file.Length, file.LastWriteUtc) : default;

        /// <summary>Espera al cable: en su propio hilo, que quien lee tiene plazo y puede dejarla.</summary>
        public ValueTask<int> ReadAsync(Memory<byte> into, long offset, CancellationToken cancel) => new(Task.Run(() => Said(() => reading.Read(into, offset)), cancel));

        public void Dispose() => reading.Dispose();
    }
}

/// <summary>Escribir con un driver.</summary>
internal sealed class DriverWriter(ITargetDriver driver) : IDeviceWriter
{
    public IPart Start(string destination, long length, WriteMode mode, DateTime lastWriteUtc)
    {
        var left = new List<string>();
        var part = driver.Start(new DriverWrite(DriverDevice.Inside(driver.Root, destination), length, lastWriteUtc, mode), left.Add);
        return new DriverDevicePart(driver.Root, part, length, [.. left.Select(l => DevicePath.Join(driver.Root, l))]);
    }

    /// <summary>Solo lo que el sistema monta como una carpeta se copia de una vez (<see cref="DeviceAbilities.IsFolder"/>).</summary>
    public Task<IPart> CopyAsync(string source, string destination, long length, CancellationToken cancel) => throw new NotSupportedException();

    public bool Discard(string part) => driver.DeletePart(DriverDevice.Inside(driver.Root, part));
}

/// <summary>Un fichero a medio escribir con un driver.</summary>
internal sealed class DriverDevicePart(string root, IDriverPart part, long length, IReadOnlyList<string> leftovers) : IPart
{
    private int _ended;

    public string Path { get; } = DevicePath.Join(root, part.Path);

    public IReadOnlyList<string> Leftovers { get; } = leftovers;

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel) => part.WriteAsync(data, offset, cancel);

    /// <summary>Lo confirma entero al final.</summary>
    public long SecureEvery => long.MaxValue;

    public void Secure()
    {
    }

    /// <summary>Confirmarlo puede llevar lo que tarde en guardar el fichero.</summary>
    public long LeftToSeal { get; } = length;

    public void Seal(DateTime lastWriteUtc)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0)
        {
            throw new InvalidOperationException(nameof(DriverDevicePart));
        }

        try
        {
            Wait(part.CompleteAsync().AsTask());
        }
        catch
        {
            Volatile.Write(ref _ended, 0);   // no se completó: hay que quitarlo
            throw;
        }
    }

    public bool Discard()
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0)
        {
            return true;
        }

        var gone = Wait(part.AbortAsync().AsTask());
        if (!gone)
        {
            Volatile.Write(ref _ended, 0);
        }

        return gone;
    }

    // Quien lo llama ya está en un hilo suyo y con plazo (IoGuard): aquí se puede esperar.
#pragma warning disable RS0030
    private static void Wait(Task task) => task.GetAwaiter().GetResult();

    private static T Wait<T>(Task<T> task) => task.GetAwaiter().GetResult();
#pragma warning restore RS0030
}

/// <summary>Recorrer y borrar con un driver.</summary>
internal sealed class DriverDeviceTree(ITargetDriver driver, IDriverTree tree) : IDeviceTree
{
    private string In(string path) => DriverDevice.Inside(driver.Root, path);

    private string Out(string relative) => DevicePath.Join(driver.Root, relative);

    public bool CanMove => false;

    public IEnumerable<FoundFile> Files(string folder, TreeLook look, IFileFilter? filter = null) =>
        (tree.List(In(folder), recursive: true, hidden: look != TreeLook.Visible) ?? []).Where(e => !e.IsFolder).Select(e => new FoundFile(Out(e.Path), e.Length, e.LastWriteUtc));

    public IReadOnlyList<string> Folders(string folder) => [.. (tree.List(In(folder), recursive: false, hidden: true) ?? []).Where(e => e.IsFolder).Select(e => Out(e.Path))];

    public void Move(string from, string to) => throw new NotSupportedException();

    public bool DeleteFile(string path, bool evenReadOnly = false)
    {
        tree.Delete(In(path));
        return true;
    }

    public bool IsEmpty(string folder) => tree.List(In(folder), recursive: false, hidden: true) is { Count: 0 };

    public bool DeleteIfEmpty(string folder)
    {
        if (!IsEmpty(folder))
        {
            return false;
        }

        tree.Delete(In(folder));
        return true;
    }

    public void DeleteEmptyInside(string folder, Action beat, CancellationToken stop)
    {
        foreach (var inner in Folders(folder))
        {
            if (stop.IsCancellationRequested)
            {
                return;
            }

            DeleteEmptyInside(inner, beat, stop);
            DeleteIfEmpty(inner);
            beat();
        }
    }
}
