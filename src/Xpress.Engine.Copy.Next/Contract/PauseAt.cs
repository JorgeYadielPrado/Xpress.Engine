namespace Xpress.Engine.Copy.Next;

/// <summary>Cuándo para un destino al pausarlo.</summary>
internal enum PauseAt
{
    /// <summary>En el acto: lo que escribe espera en el mismo byte y sigue desde ahí. Por defecto.</summary>
    Now,

    /// <summary>Al terminar lo que ya está copiando: no empieza nada nuevo.</summary>
    NextFile,
}
