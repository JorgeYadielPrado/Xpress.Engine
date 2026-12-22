namespace Xpress.Engine.Copy.Next.Features.Sync;

/// <summary>Lo que hace falta saber de un destino para tocarlo: dónde está, si está y qué va hacia él.</summary>
internal sealed class SyncTarget(string root, bool online)
{
    public string Root { get; set; } = root;
    public bool Online { get; set; } = online;

    /// <summary>Hacia dónde va algo en cola o copiándose.</summary>
    public Dictionary<TransferId, string> Open { get; } = [];

    /// <summary>Cómo está ahora (una copia).</summary>
    public SyncView View(TargetId id) => new(id, Root, Online, new HashSet<string>(Open.Values, Paths.Comparer));
}
