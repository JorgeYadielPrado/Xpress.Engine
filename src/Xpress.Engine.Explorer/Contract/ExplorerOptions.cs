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
    /// Cómo se copia a un disco que no es ya un destino del motor, por su raíz. Al pegar en él pasa a serlo, y sigue siéndolo. Por defecto no
    /// se le deja marca de sesión: pegar en un disco no escribe en él nada que no se pidió.
    /// </summary>
    public Func<string, TargetConfig> TargetFor { get; init; } = _ => new TargetConfig { SessionMarker = false, AutoRequeueNoRoom = false };
}
