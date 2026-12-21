namespace Xpress.Engine.Copy.Next;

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

/// <summary>Cómo copia un destino compartido sus ficheros pequeños.</summary>
internal enum SmallFileCopy
{
    /// <summary>Cada destino copia él mismo los suyos, entero y de uno en uno, como la suite. Por defecto.</summary>
    Direct,

    /// <summary>Por el lector compartido, como los grandes: se leen una vez para todos.</summary>
    Shared,
}

/// <summary>
/// La configuración de un destino. El motor no decide cómo tratar un destino: ejecuta lo configurado
/// aquí; una configuración imposible se rechaza al crearla.
/// </summary>
internal sealed record TargetConfig
{
    private readonly long _smallFileLimit = 1024 * 1024;

    public ReadMode Read { get; init; } = ReadMode.Shared;

    public SmallFileCopy SmallFiles { get; init; } = SmallFileCopy.Direct;

    /// <summary>Por debajo de este tamaño un fichero es pequeño. Por defecto 1 MB.</summary>
    public long SmallFileLimit
    {
        get => _smallFileLimit;
        init
        {
            if (value <= 0) throw Texts.Error(m => new ArgumentOutOfRangeException(nameof(SmallFileLimit), m), TextKey.SmallFileLimitOutOfRange);
            _smallFileLimit = value;
        }
    }

    /// <summary>Si un fichero de este tamaño lo copia el propio destino entero (sin el lector compartido).</summary>
    public bool CopiesDirect(long length) => Read == ReadMode.Shared && SmallFiles == SmallFileCopy.Direct && length < SmallFileLimit;
}
