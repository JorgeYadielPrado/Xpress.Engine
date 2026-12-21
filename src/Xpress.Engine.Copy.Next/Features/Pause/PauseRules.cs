namespace Xpress.Engine.Copy.Next.Features.Pause;

/// <summary>
/// La pausa de un destino: la suya (en el acto o entre ficheros) más la general del motor. Puro: una
/// tabla de estados que se prueba entera (<c>PauseRulesTests</c>).
/// </summary>
/// <param name="Now">Pausado por él en el acto.</param>
/// <param name="NextFile">Pausado por él entre ficheros (con <paramref name="Now"/>, manda «en el acto»).</param>
/// <param name="Engine">Pausa general del motor.</param>
internal sealed record PauseRules(bool Now, bool NextFile, bool Engine)
{
    public static PauseRules Running(bool enginePaused) => new(false, false, enginePaused);

    /// <summary>Puede empezar un fichero nuevo.</summary>
    public bool CanStartFile => !Engine && !Now && !NextFile;

    /// <summary>Lo que está escribiendo tiene que parar ya.</summary>
    public bool MustStop => Engine || Now;

    /// <summary>Pausado por él (no solo por la general).</summary>
    public bool ByItself => Now || NextFile;

    /// <summary>Se muestra en pausa (también entre ficheros mientras termina lo suyo).</summary>
    public bool ShownPaused => MustStop || NextFile;

    public PauseRules Pause(PauseAt at) => at == PauseAt.Now ? this with { Now = true, NextFile = false } : Now ? this : this with { NextFile = true };

    public PauseRules Resume() => this with { Now = false, NextFile = false };

    public PauseRules WithEngine(bool paused) => this with { Engine = paused };
}
