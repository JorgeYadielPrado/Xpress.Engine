namespace Xpress.Engine.Copy.Next;

/// <summary>Cuándo para un destino al pausarlo.</summary>
internal enum PauseAt
{
    /// <summary>En el acto: lo que escribe espera en el mismo byte y sigue desde ahí. Si otros destinos necesitan su RAM o su lector, se corta y se copiará entero después. Por defecto.</summary>
    Now,

    /// <summary>Al terminar lo que ya está copiando: no empieza nada nuevo.</summary>
    NextFile,
}
