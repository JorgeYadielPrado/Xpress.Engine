namespace Xpress.Engine.Copy.Internal;

/// <summary>La marca de sesión de un destino: si está en el disco o si el disco no la admitió.</summary>
internal sealed class TargetMarker
{
    /// <summary>Candado propio para escribirla o borrarla (E/S fuera del candado del núcleo).</summary>
    public Lock Lock { get; } = new();

    /// <summary>La marca está en el disco ahora.</summary>
    public bool OnDisk { get; set; }

    /// <summary>Cuándo la escribió este engine por última vez (para refrescar su fecha mientras copia).</summary>
    public DateTime WrittenUtc { get; set; }

    /// <summary>Se escribió alguna vez en esta sesión: el dispositivo la tiene y solo se le reconoce por ella.</summary>
    public bool Ever { get; set; }

    /// <summary>Sondas seguidas sin ver la marca (solo la toca la reconexión, de una en una).</summary>
    public int MissingProbes { get; set; }

    /// <summary>El dispositivo no admitió la marca: se reconocerá por identidad y ficheros.</summary>
    public bool Failed { get; set; }
}
