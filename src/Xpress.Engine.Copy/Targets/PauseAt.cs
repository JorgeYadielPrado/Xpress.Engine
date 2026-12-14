namespace Xpress.Engine.Copy;

/// <summary>Cuándo se para un destino al pausarlo (<see cref="Target.Pause"/>).</summary>
public enum PauseAt
{
    /// <summary>En el momento: lo que está en curso se queda donde está. Por defecto.</summary>
    Now,

    /// <summary>
    /// Entre ficheros: lo que está en curso termina entero y no empieza otro. Para soltar el
    /// dispositivo sin perder lo ya escrito (un driver que no puede reanudar a mitad de fichero).
    /// </summary>
    NextFile,
}
