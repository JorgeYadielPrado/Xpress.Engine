namespace Xpress.Engine.Convert;

/// <summary>Por qué no se pudo llevar la cola en un fichero, o traerla. Su texto está en los recursos, con el mismo nombre.</summary>
internal enum CarryProblem
{
    /// <summary>No queda nada por convertir.</summary>
    NothingLeft,
    QueueNotWritable,
    QueueNotReadable,
    NotAQueue,

    /// <summary>Lo escribió una versión más nueva.</summary>
    NewerQueue,

    /// <summary>Lo convertido no salía en el disco del fichero.</summary>
    NoSamePlace,
}

/// <summary>Dónde sale lo de una cola traída de otro equipo.</summary>
internal enum CarryPlace
{
    /// <summary>Donde salía, en el mismo disco que el fichero.</summary>
    Same,

    /// <summary>Junto a cada original.</summary>
    Beside,

    /// <summary>En una carpeta, con las subcarpetas que tenía.</summary>
    Folder,
}

/// <summary>Qué trae una cola, antes de aceptarla.</summary>
/// <param name="Found">Cuántos se encuentran aquí.</param>
/// <param name="Missing">Los nombres de los que no.</param>
/// <param name="MissingImages">Las marcas de agua que no están en este equipo.</param>
/// <param name="CanStay">Puede salir donde salía.</param>
internal sealed record CarriedLook(int Found, IReadOnlyList<string> Missing, IReadOnlyList<string> MissingImages, bool CanStay);

/// <summary>Qué se hizo con una cola traída.</summary>
/// <param name="Added">Los que entraron en la cola.</param>
/// <param name="Already">Los que ya estaban convertidos, o en la cola.</param>
/// <param name="Missing">Los que no se encuentran.</param>
/// <param name="Refused">Los que saldrían encima de su original.</param>
internal sealed record CarriedLoad(int Added, int Already, int Missing, int Refused);
