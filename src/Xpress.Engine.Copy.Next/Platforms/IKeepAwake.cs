namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Pedir al sistema que el equipo no se duerma solo. La pantalla sí puede apagarse, y quien lo suspende a mano o cierra la tapa manda.
/// </summary>
internal interface IKeepAwake
{
    /// <summary>
    /// Empieza a pedirlo; se deja de pedir al soltarlo, y también si el programa se cae. Null si este sistema no sabe: se copia igual.
    /// </summary>
    /// <param name="reason">Por qué. El sistema se lo enseña a quien pregunta qué lo tiene despierto.</param>
    IDisposable? Start(string reason);
}
