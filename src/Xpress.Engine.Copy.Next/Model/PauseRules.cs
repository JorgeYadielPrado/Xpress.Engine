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
/// <param name="Changing">La pausa interna: cuántos hacen algo en él ahora (comprobar, borrar, renombrar, mover). Mientras, no se escribe.</param>
/// <param name="EndsFile">No puede hacer otra cosa con un fichero a medias: en la pausa interna acaba el que escribe y no empieza otro.</param>
internal sealed record PauseRules(bool Now, bool NextFile, bool Engine, bool Offline = false, bool Unmarked = false, int Changing = 0, bool EndsFile = false)
{
    public static PauseRules Running(bool enginePaused, bool unmarked = false, bool endsFile = false) => new(false, false, enginePaused, Unmarked: unmarked, EndsFile: endsFile);

    /// <summary>Puede empezar un fichero nuevo.</summary>
    public bool CanStartFile => !Engine && !Now && !NextFile && !Offline && !Unmarked && Changing == 0;

    /// <summary>Lo que está escribiendo tiene que cortarse ya: solo si no hay dónde escribirlo.</summary>
    public bool MustStop => Offline;

    /// <summary>
    /// Lo que está escribiendo espera donde está, en el mismo byte (en pausa, mientras no estorbe a los demás). También si además se
    /// desconecta: lo que se corta no sigue antes.
    /// </summary>
    public bool MustHold => Engine || Now || (Changing > 0 && !EndsFile);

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
