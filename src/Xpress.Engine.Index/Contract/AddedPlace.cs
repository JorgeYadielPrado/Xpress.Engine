namespace Xpress.Engine.Index;

/// <summary>Qué pasó al añadir un sitio.</summary>
internal enum AddOutcome
{
    Added,

    /// <summary>Ahí no hay una carpeta.</summary>
    NotFound,

    /// <summary>Ya está en el índice, él o una carpeta que lo lleva dentro (o que él llevaría dentro): lo encontrado saldría dos veces.</summary>
    Overlaps,
}

/// <param name="Place">El añadido, o con el que choca.</param>
internal sealed record AddedPlace(AddOutcome Outcome, PlaceInfo? Place);
