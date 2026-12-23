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

    /// <summary>Cómo se mira cada disco, por su raíz. Se cambia después con <see cref="FileExplorer.SetView"/>. Por defecto, siempre del disco.</summary>
    public Func<string, DiskView> ViewOf { get; init; } = _ => new DiskView();

    /// <summary>Cuántas carpetas se recuerdan de cada disco; al pasarse se olvidan las que llevan más sin leerse. Por defecto 20.000.</summary>
    public int RememberedFolders { get; init; } = 20_000;

    /// <summary>
    /// Cómo se copia a un disco que no es ya un destino del motor, por su raíz. Al pegar en él pasa a serlo, y sigue siéndolo. Por defecto no
    /// se le deja marca de sesión: pegar en un disco no escribe en él nada que no se pidió.
    /// </summary>
    public Func<string, TargetConfig> TargetFor { get; init; } = _ => new TargetConfig { SessionMarker = false, AutoRequeueNoRoom = false };
}
