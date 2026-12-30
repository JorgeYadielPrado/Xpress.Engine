namespace Xpress.Engine.Copy;

/// <summary>
/// Un destino: un aparato, y lo que se le está copiando. Es uno solo desde que entra en el motor hasta que se retira,
/// también mientras está desconectado. Sabe de sí mismo: quien necesita algo de él se lo pregunta, y nadie se guarda una
/// copia. Lo que lleva lo reparte en sus partes. Solo lo toca el coordinador: no necesita candados.
/// </summary>
internal sealed class Target(TargetId id, IDevice device, TargetConfig config, Guid session, bool connected = true)
{
    public TargetId Id { get; } = id;
    public IDevice Device { get; private set; } = device;

    /// <summary>La que dio el cliente; lo que no dijo, como es el aparato.</summary>
    public TargetConfig Config { get; private set; } = config.On(device);

    /// <summary>La copia de ahora: la que dice su marca.</summary>
    public Guid Session { get; private set; } = session;

    /// <summary>Cómo se escribe en él lo próximo que se empiece.</summary>
    public WriteMode WriteMode { get; set; } = config.WriteMode;

    /// <summary>El nombre que se le puso. Lo recuerda el cliente: el motor solo mientras lo tiene.</summary>
    public string? Alias { get; set; }
    public string Name => Alias ?? Device.Root;

    /// <summary>Lo que el cliente anotó de él (nombre, tipo…). El motor no lo mira: va al historial.</summary>
    public IReadOnlyDictionary<string, string> Labels { get; set; } = new Dictionary<string, string>();

    public bool IsConnected { get; private set; } = connected;

    /// <summary>Sus números de serie. El de su volumen cambia si lo formatean: son los de la última vez que se supo que era él.</summary>
    public DeviceIdentity Identity { get; private set; } = device.Data.Identity;

    /// <summary>Qué aparato es: el suyo no cambia nunca. Null, aún no se le ha puesto.</summary>
    public Guid? Uuid { get; private set; }

    /// <summary>Lo lleva escrito. Si no se pudo (lleno, solo lectura), se le reconoce por lo demás.</summary>
    public bool IsUuidThere { get; private set; }

    /// <summary>Lo que se le dejó escrito para reconocerlo si se va y vuelve.</summary>
    public TargetMark Mark { get; } = new();

    /// <summary>Lo último que se le copió: sin marca, la prueba de que es él.</summary>
    public TargetProof Proof { get; } = new();

    /// <summary>La vigilancia de si sigue ahí.</summary>
    public TargetWatch Watch { get; } = new();

    /// <summary>Lo que hay y va a haber en él por esta copia.</summary>
    public TargetContents Contents { get; private set; } = new();

    /// <summary>El sitio que queda en él y lo que espera a que lo haya.</summary>
    public TargetRoom Room { get; } = new();

    /// <summary>Bytes que quedan para algo nuevo: los libres menos lo que ya va hacia él. Null: no se sabe.</summary>
    public long? RoomLeft => Room.Free - Contents.Counts.BytesPending;

    /// <summary>Si se le puede dar un fichero nuevo: la pausa, la conexión, la marca y que nadie lo esté tocando.</summary>
    public PauseRules Gate { get; set; } = new(false, false, false);

    /// <summary>Lo que otros tocan en él mientras se copia.</summary>
    public TouchedPaths Touched { get; } = new();

    /// <summary>Alguna vez tuvo trabajo: no se retira.</summary>
    public bool Used { get; set; }

    /// <summary>Lo que va hacia él.</summary>
    public TargetWork Work { get; } = new();

    /// <summary>Por lo que a la marca toca, puede empezar ficheros: no la lleva, ya está, o el aparato no la admite.</summary>
    public bool IsMarked => !Config.SessionMarker || Mark.IsOnDevice || Mark.IsRefused;

    /// <summary>Lo que tiene que decir su marca si sigue siendo él: la suya o, mientras no se le copie nada, la que trajo. Null: no lleva.</summary>
    public Guid? Marked => Mark.IsOnDevice ? Session : Mark.Brought;

    /// <summary>Esa marca es la suya, o la que trajo.</summary>
    public bool IsKnownBy(Guid mark) => Session == mark || Mark.Brought == mark;

    /// <summary>Tuvo la marca en su aparato: solo se le reconoce por ella.</summary>
    public bool OnlyByMark => Config.SessionMarker && Mark.WasEver;

    /// <summary>Desde ahora, qué se hace con lo que no quepa.</summary>
    public void SetNoRoom(bool keep, bool autoRequeue) => Config = Config with { KeepNoRoom = keep, AutoRequeueNoRoom = autoRequeue };

    /// <summary>Lleva escrito que es ese.</summary>
    public void IsNamed(Guid uuid) => (Uuid, IsUuidThere) = (uuid, true);

    /// <summary>Se sabe que es ese, pero no lo lleva: hay que escribírselo.</summary>
    public void Is(Guid uuid) => (Uuid, IsUuidThere) = (uuid, false);

    /// <summary>Se sabe que es él, y estos son sus números ahora.</summary>
    public void Has(DeviceIdentity identity) => Identity = identity.IsEmpty ? Identity : identity;

    /// <summary>El que se le va a escribir: el suyo de antes o, si nunca tuvo, uno nuevo.</summary>
    public Guid ToName() => Uuid ??= Guid.NewGuid();

    /// <summary>Ya no lo lleva: se lo borraron.</summary>
    public void LostUuid() => IsUuidThere = false;

    public void Leave()
    {
        IsConnected = false;
        Mark.Missing = 0;
    }

    /// <summary>
    /// Es este mismo, por otra conexión: desde ahora se le habla por ella. Lo que el sistema monta como una carpeta no lo necesita: se le
    /// habla siempre igual.
    /// </summary>
    public void Arrives(IDevice device)
    {
        if (!device.Can.IsFolder && Paths.Comparer.Equals(device.Root, Device.Root))
        {
            Device = device;
        }
    }

    public void ComeBack(string root)
    {
        Device.IsNowAt(root);
        IsConnected = true;
        Mark.Missing = 0;
    }

    /// <summary>Empieza otra copia: lo de antes se olvida y la marca hay que volver a escribirla.</summary>
    public void Renew(Guid session)
    {
        Session = session;
        Contents = new TargetContents();
        Mark.Outdated();
        Proof.Clear();
    }
}

/// <summary>La marca de un destino.</summary>
internal sealed class TargetMark
{
    /// <summary>Está en el aparato, con la sesión de ahora.</summary>
    public bool IsOnDevice { get; private set; }

    /// <summary>Alguna vez la tuvo.</summary>
    public bool WasEver { get; private set; }

    /// <summary>El aparato no la admite (lleno, solo lectura): se sigue sin ella.</summary>
    public bool IsRefused { get; private set; }

    /// <summary>
    /// La de otra copia que ya traía al conectarlo. No se pisa hasta copiarle algo: con ella se puede seguir la que quedó a medias. Mientras, sirve
    /// para saber que es él.
    /// </summary>
    public Guid? Brought { get; set; }

    /// <summary>Se le va a copiar algo: sin poder escribirla, se sigue sin ella. Al conectarlo solo se intenta.</summary>
    public bool IsNeeded { get; set; }

    /// <summary>Se está escribiendo.</summary>
    public bool IsWriting { get; set; }

    /// <summary>La nota del cliente que aún no se ha escrito en ella. Null: nada que escribir.</summary>
    public string? Note { get; set; }

    /// <summary>Vueltas seguidas en que no estaba.</summary>
    public int Missing { get; set; }

    public void Placed()
    {
        (IsOnDevice, WasEver) = (true, true);
        Brought = null;
        Missing = 0;
    }

    /// <summary>La tuvo, y no se sabe si sigue (el aparato no está).</summary>
    public void WasThere() => WasEver = true;

    public void Refused() => IsRefused = true;

    /// <summary>Un alias como se guarda: en mayúsculas, en una línea y sin pasarse. Null: ninguno.</summary>
    public static string? CleanAlias(string? alias)
    {
        var clean = new string([.. (alias ?? "").Select(c => char.IsControl(c) ? ' ' : c)]).Trim();
        return clean.Length == 0 ? null : clean[..Math.Min(clean.Length, _longestAlias)].ToUpperInvariant();
    }

    private const int _longestAlias = 200;

    public void Outdated()
    {
        (IsOnDevice, IsRefused) = (false, false);
        Missing = 0;
    }
}

/// <summary>Unos pocos ficheros que se le copiaron a un destino.</summary>
internal sealed class TargetProof
{
    private const int _size = 8;

    private readonly Queue<(string Relative, long Length)> _files = new();

    public IReadOnlyList<(string Relative, long Length)> Files => [.. _files];

    public void Add(string relative, long length)
    {
        _files.Enqueue((relative, length));
        if (_files.Count > _size)
        {
            _files.Dequeue();
        }
    }

    public void Clear() => _files.Clear();
}

/// <summary>Cómo va la vigilancia de un destino.</summary>
internal sealed class TargetWatch
{
    /// <summary>Se está mirando si sigue ahí tras un error.</summary>
    public bool IsChecking { get; set; }

    /// <summary>No contestó: no se le vuelve a mirar hasta entonces.</summary>
    public DateTimeOffset QuietUntil { get; set; }

    /// <summary>Parciales (relativos a su raíz) que no se pudieron quitar porque se fue con ellos.</summary>
    public HashSet<string> Leftovers { get; } = new(Paths.Comparer);
}
