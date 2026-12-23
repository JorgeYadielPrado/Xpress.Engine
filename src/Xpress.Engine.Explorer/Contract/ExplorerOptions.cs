using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer;

/// <summary>Ajustes del explorador. Todo tiene un valor por defecto.</summary>
internal sealed record ExplorerOptions
{
    /// <summary>La papelera del sistema. Sin ella (por defecto), solo se borra del todo.</summary>
    public IRecycleBin? RecycleBin { get; init; }

    /// <summary>Cuánto se espera a que un disco conteste. Por defecto 30 s, como el motor.</summary>
    public TimeSpan AnswerLimit { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Cuánto espera un cambio en un aparato que hace una sola cosa a la vez a que acabe el fichero que está subiendo. Por defecto 30 minutos: un
    /// vídeo grande por USB 2.
    /// </summary>
    public TimeSpan BusyLimit { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Cómo se mira cada tipo de dispositivo. Se cambia después con <see cref="FileExplorer.SetViewAsync"/>.</summary>
    public DeviceViews Views { get; init; } = new();

    /// <summary>De qué tipo es el disco de una raíz: lo dice la app, que es quien los detecta. Por defecto, un disco.</summary>
    public Func<string, DeviceType> TypeOf { get; init; } = _ => DeviceType.Disk;

    /// <summary>
    /// Enterarse de lo que cambian otros programas (el Finder, el Explorador de Windows) en las carpetas abiertas y en los destinos del motor: los
    /// paneles se ponen al día solos y lo que alguien borra deja de contar. En modo virtual, no. Por defecto sí.
    /// </summary>
    public bool WatchOutside { get; init; } = true;

    /// <summary>
    /// Anotar en el historial del motor lo que otro programa borra en sus destinos, si se sabía que estaba. Lo que el motor entregó se anota
    /// siempre. Por defecto sí.
    /// </summary>
    public bool RecordOutsideDeletes { get; init; } = true;

    /// <summary>Anotar en el historial del motor lo que otro programa copia a sus destinos, cuando acaba. Por defecto sí.</summary>
    public bool RecordOutsideCopies { get; init; } = true;

    /// <summary>De lo que copia otro programa, lo más pequeño que esto no se anota: suele ser del sistema. Por defecto 1 MB.</summary>
    public long OutsideCopyMinBytes { get; init; } = 1024 * 1024;

    /// <summary>Cuántas carpetas se recuerdan de cada disco; al pasarse se olvidan las que llevan más sin leerse. Por defecto 20.000.</summary>
    public int RememberedFolders { get; init; } = 20_000;

    /// <summary>
    /// Cómo se copia a un disco que no es ya un destino del motor, por su raíz. Al pegar en él pasa a serlo, y sigue siéndolo. Por defecto no
    /// se le deja marca de sesión: pegar en un disco no escribe en él nada que no se pidió.
    /// </summary>
    public Func<string, TargetConfig> TargetFor { get; init; } = _ => new TargetConfig { SessionMarker = false, AutoRequeueNoRoom = false };
}
