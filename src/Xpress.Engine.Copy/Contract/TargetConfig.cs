namespace Xpress.Engine.Copy;

/// <summary>Cómo lee un destino lo que copia.</summary>
internal enum ReadMode
{
    /// <summary>
    /// Del lector del volumen de origen, junto con los demás destinos compartidos: cada fichero se lee
    /// una vez para todos. Por defecto.
    /// </summary>
    Shared,

    /// <summary>Con su propio lector y escritor (memorias lentas, teléfonos): no frena ni comparte nada.</summary>
    Isolated,
}

/// <summary>Con cuánto lee por delante un destino aislado.</summary>
internal sealed record IsolatedRead
{
    /// <param name="chunk">Lo que lee de una vez. Por defecto 2 MB, como Xpress.</param>
    /// <param name="maxRam">Lo leído y sin escribir que puede tener. Por defecto 200 MB, como Xpress.</param>
    public IsolatedRead(int chunk = 2 * 1024 * 1024, long maxRam = 200L * 1024 * 1024)
    {
        if (chunk is <= 0 or > int.MaxValue / 2)
        {
            throw Texts.Error(m => new ArgumentOutOfRangeException(nameof(chunk), m), TextKey.IsolatedChunkOutOfRange);
        }

        if (chunk > maxRam)
        {
            throw Texts.Error(m => new ArgumentOutOfRangeException(nameof(maxRam), m), TextKey.IsolatedChunkTooBig);
        }

        (Chunk, MaxRam) = (chunk, maxRam);
    }

    public int Chunk { get; }
    public long MaxRam { get; }
}

/// <summary>Cómo copia un destino compartido sus ficheros pequeños.</summary>
internal enum SmallFileCopy
{
    /// <summary>Cada destino copia él mismo los suyos, entero y de uno en uno, como la suite. Por defecto.</summary>
    Direct,

    /// <summary>Por el lector compartido, como los grandes: se leen una vez para todos.</summary>
    Shared,
}

/// <summary>Cómo escribe un destino. Lo elige el cliente, que sabe qué es: la suite escribe sin caché en los discos internos.</summary>
internal enum WriteMode
{
    /// <summary>Con la caché de disco del sistema. Vale en cualquier destino. Por defecto.</summary>
    Buffered,

    /// <summary>
    /// Sin ella: lo escrito no la llena, que con muchos discos a la vez compite con todo lo demás. Los pequeños
    /// (<see cref="TargetConfig.SmallFileLimit"/>) van igualmente con caché.
    /// </summary>
    Unbuffered,
}

/// <summary>
/// La configuración de un destino. El motor no decide cómo tratar un destino: ejecuta lo configurado
/// aquí; una configuración imposible se rechaza al crearla.
/// </summary>
internal sealed record TargetConfig
{
    private readonly long _smallFileLimit = 1024 * 1024;
    private readonly long? _maxRam;

    /// <summary>Cómo lee. Null, como sea su dispositivo: un disco, compartido; una memoria, aislada.</summary>
    public ReadMode? Read { get; init; }

    /// <summary>Su trozo y su RAM, si lee aislado.</summary>
    public IsolatedRead Isolated { get; init; } = new();

    /// <summary>Cómo escribe. Se puede cambiar luego (<see cref="CopyTarget.SetWriteModeAsync"/>).</summary>
    public WriteMode WriteMode { get; init; } = WriteMode.Buffered;

    public SmallFileCopy SmallFiles { get; init; } = SmallFileCopy.Direct;

    /// <summary>
    /// Lo que no cabe espera en su lista «No caben». Si no, se descarta: ni sale en ella ni se copia después. Por defecto, sí.
    /// </summary>
    public bool KeepNoRoom { get; init; } = true;

    /// <summary>
    /// Lo que espera en «No caben» entra solo cuando hay sitio (alguien borró algo). Si no, espera a que se pida. Por
    /// defecto, sí.
    /// </summary>
    public bool AutoRequeueNoRoom { get; init; } = true;

    /// <summary>
    /// Deja la marca de sesión en la raíz antes del primer fichero (y se queda al terminar): reconoce el
    /// dispositivo con certeza si se desconecta y vuelve. Por defecto, sí.
    /// </summary>
    public bool SessionMarker { get; init; } = true;

    /// <summary>Hasta este tamaño, incluido, un fichero es pequeño. Por defecto 1 MB.</summary>
    public long SmallFileLimit
    {
        get => _smallFileLimit;
        init
        {
            if (value <= 0)
            {
                throw Texts.Error(m => new ArgumentOutOfRangeException(nameof(SmallFileLimit), m), TextKey.SmallFileLimitOutOfRange);
            }

            _smallFileLimit = value;
        }
    }

    /// <summary>
    /// RAM leída y sin escribir que puede tener este destino compartido; null usa
    /// <see cref="MemoryOptions.ProcessRam"/>.
    /// </summary>
    public long? MaxRam
    {
        get => _maxRam;
        init
        {
            if (value is <= 0)
            {
                throw Texts.Error(m => new ArgumentOutOfRangeException(nameof(MaxRam), m), TextKey.MaxRamPositive);
            }

            _maxRam = value;
        }
    }

    /// <summary>La de un destino en ese dispositivo: lo que no se dijo, como es él.</summary>
    public TargetConfig On(IDevice device) => this with { Read = Read ?? device.Read, SmallFiles = device.Can.IsFolder ? SmallFiles : SmallFileCopy.Shared };

    /// <summary>Por qué no se puede copiar así en ese dispositivo; null, se puede.</summary>
    public TextKey? Refuses(IDevice device, WriteMode mode, int sharedChunk) =>
        device.Can.OnlyIsolated && Read == ReadMode.Shared ? TextKey.DeviceOnlyIsolated
        : mode == WriteMode.Unbuffered && !device.Can.Unbuffered ? TextKey.DeviceNotUnbuffered
        : CanWrite(mode, sharedChunk) ? null : TextKey.UnbufferedChunkAlignment;

    /// <summary>Con ese modo, cómo se escribe un fichero de este tamaño: uno pequeño sin caché paga más de lo que gana.</summary>
    public WriteMode ModeFor(WriteMode mode, long length) => length <= SmallFileLimit ? WriteMode.Buffered : mode;

    /// <summary>Si con ese modo se puede escribir lo que lee: sin caché, en trozos alineados.</summary>
    public bool CanWrite(WriteMode mode, int sharedChunk) =>
        mode == WriteMode.Buffered || (Read == ReadMode.Isolated ? Isolated.Chunk : sharedChunk) % Platforms.IDiskFiles.Alignment == 0;

    /// <summary>Si un fichero de este tamaño lo copia el propio destino entero (sin el lector compartido).</summary>
    public bool CopiesDirect(long length) => Read != ReadMode.Isolated && SmallFiles == SmallFileCopy.Direct && length <= SmallFileLimit;
}
