namespace Xpress.Engine.Index;

/// <summary>Cómo está lo que se sabe de un sitio.</summary>
internal enum PlaceState
{
    /// <summary>Aún no se ha leído nunca, o se está leyendo por primera vez.</summary>
    Reading,

    /// <summary>Al día.</summary>
    Ready,

    /// <summary>Se busca en lo que se sabía mientras se pone al día.</summary>
    Updating,

    /// <summary>No está conectado: se busca en lo último que se supo.</summary>
    Away,
}

/// <summary>Un disco o una carpeta del índice, en un instante.</summary>
/// <param name="Path">Dónde está ahora; si no está conectado, dónde estuvo.</param>
/// <param name="Volume">El nombre de su disco, si se sabe: dice cuál hay que enchufar.</param>
/// <param name="ReadAt">Cuándo se leyó entero por última vez.</param>
internal sealed record PlaceInfo(Guid Id, string Path, string? Volume, PlaceState State, int Files, int Folders, long Bytes, DateTimeOffset? ReadAt);
