namespace Xpress.Engine.Copy.Next;

/// <summary>Qué hace una tirada en cada destino.</summary>
internal enum CopyMode
{
    /// <summary>Copia lo tirado; no borra nada. Por defecto.</summary>
    Copy,

    /// <summary>Borra del destino lo que no está en lo tirado, sin copiar nada.</summary>
    Differences,

    /// <summary>Espejo: borra lo que sobra y copia lo que falta o cambió.</summary>
    Mirror,

    /// <summary>Como <see cref="Mirror"/>, pero lo que ya está en otro sitio se mueve al suyo en vez de copiarse.</summary>
    Sync,
}

/// <summary>Un fichero de una vista previa: su ruta dentro del destino y su tamaño.</summary>
internal sealed record SyncFile(string Path, long Length);

/// <summary>Un fichero que se movería dentro del destino.</summary>
internal sealed record SyncMove(string From, string To, long Length);

/// <summary>Lo que haría una tirada en un destino, sin tocar nada: para confirmar antes, porque borrar no se deshace.</summary>
/// <param name="Scopes">Las carpetas del destino en las que se borraría lo que sobra; fuera de ellas no se toca nada.</param>
/// <param name="Refused">Por qué ese destino no se tocaría en absoluto (null: se puede).</param>
/// <param name="Reason">Lo mismo, en el idioma del motor.</param>
internal sealed record SyncPlan(
    TargetId TargetId,
    IReadOnlyList<string> Scopes,
    IReadOnlyList<SyncFile> Delete,
    IReadOnlyList<SyncMove> Move,
    IReadOnlyList<SyncFile> Copy,
    ReasonCode? Refused = null,
    string? Reason = null)
{
    public long DeleteBytes => Delete.Sum(f => f.Length);
    public long CopyBytes => Copy.Sum(f => f.Length);
}
