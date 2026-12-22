namespace Xpress.Engine.Copy.Next;

/// <summary>
/// La pausa de un destino: la suya (en el acto o entre ficheros) más la general del motor. Puro: una
/// tabla de estados que se prueba entera (<c>PauseRulesTests</c>).
/// </summary>
/// <param name="Now">Pausado por él en el acto.</param>
/// <param name="NextFile">Pausado por él entre ficheros (con <paramref name="Now"/>, manda «en el acto»).</param>
/// <param name="Engine">Pausa general del motor.</param>
/// <param name="Offline">Desconectado: una pausa forzada en el acto, que no se ve como pausa.</param>
/// <param name="Unmarked">Aún sin su marca de sesión: no empieza nada hasta que quede.</param>
/// <param name="Keeps">Pausado en el acto, se queda en el mismo byte (uno aislado); si no, lo que escribe se corta y vuelve a la cola.</param>
/// <param name="Changing">Cuántos lo están tocando por fuera: no empieza nada, y lo que escribe termina.</param>
internal sealed record PauseRules(bool Now, bool NextFile, bool Engine, bool Offline = false, bool Unmarked = false, bool Keeps = false, int Changing = 0)
{
    public static PauseRules Running(bool enginePaused, bool unmarked = false, bool keeps = false) => new(false, false, enginePaused, Unmarked: unmarked, Keeps: keeps);

    /// <summary>Puede empezar un fichero nuevo.</summary>
    public bool CanStartFile => !Engine && !Now && !NextFile && !Offline && !Unmarked && Changing == 0;

    /// <summary>Lo que está escribiendo tiene que cortarse ya.</summary>
    public bool MustStop => Offline || (!Keeps && (Engine || Now));

    /// <summary>Lo que está escribiendo espera donde está. También si además se desconecta: lo que se corta no sigue antes.</summary>
    public bool MustHold => Keeps && (Engine || Now);

    /// <summary>Pausado por él (no solo por la general).</summary>
    public bool ByItself => Now || NextFile;

    /// <summary>Se muestra en pausa (también entre ficheros mientras termina lo suyo). Desconectado no es pausa.</summary>
    public bool ShownPaused => Engine || Now || NextFile;

    public PauseRules Pause(PauseAt at) => at == PauseAt.Now ? this with { Now = true, NextFile = false } : Now ? this : this with { NextFile = true };

    public PauseRules Resume() => this with { Now = false, NextFile = false };

    public PauseRules WithEngine(bool paused) => this with { Engine = paused };

    public PauseRules WithChange(int more) => this with { Changing = Changing + more };

    public PauseRules WithReadiness(bool online, bool marked) => this with { Offline = !online, Unmarked = !marked };
}
