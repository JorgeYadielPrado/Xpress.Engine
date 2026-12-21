namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>Qué es el dispositivo que se registra.</summary>
internal enum Arrival
{
    /// <summary>El destino conectado que ya estaba en esa raíz.</summary>
    Same,

    /// <summary>Un destino desconectado que vuelve (por su marca o por su identidad y sus ficheros).</summary>
    Back,

    /// <summary>Un destino nuevo.</summary>
    New,
}

/// <summary>La decisión de un registro.</summary>
/// <param name="Target">El destino que es (con <see cref="Arrival.Same"/> o <see cref="Arrival.Back"/>).</param>
/// <param name="Displaced">Un destino conectado en esa raíz que resulta ser otro dispositivo: se da por desconectado.</param>
/// <param name="Adopt">La sesión de la marca, válida y de nadie: el destino nuevo sigue con ella.</param>
/// <param name="Candidates">Con más de uno, nadie es él con certeza (ambiguo).</param>
/// <param name="Twin">Otro destino conectado con los mismos datos (o su marca): se avisa.</param>
internal sealed record Registration(
    Arrival Arrival,
    TargetId? Target = null,
    ReconnectHow How = ReconnectHow.Marker,
    TargetId? Displaced = null,
    Guid? Adopt = null,
    IReadOnlyList<TargetId>? Candidates = null,
    TargetId? Twin = null);

/// <summary>
/// Quién es el dispositivo que se registra en una raíz. Puro. La marca manda: es ese destino, con certeza.
/// Sin marca, por identidad solo destinos desconectados que nunca tuvieron marca, con todas las claves
/// comunes iguales y ficheros suyos presentes; si son varios, no se adivina. Ante la duda, es nuevo.
/// </summary>
internal static class TargetRules
{
    public static Registration Decide(
        IReadOnlyDictionary<TargetId, RegisteredTarget> targets,
        string root,
        Guid? marker,
        bool markerValid,
        DeviceIdentity identity,
        IReadOnlyCollection<TargetId> evidenced)
    {
        // 1. Su marca: es ese destino. Desconectado, vuelve (esté donde esté); conectado en esa raíz, es él.
        var owner = marker is { } session ? targets.FirstOrDefault(t => t.Value.Session == session) : default;
        if (owner.Value is { Connected: false }) return new(Arrival.Back, owner.Key, ReconnectHow.Marker);
        if (owner.Value is { } found && Paths.Comparer.Equals(found.Root, root)) return new(Arrival.Same, owner.Key);

        // 2. Un destino conectado en esa raíz: solo es él si el disco lo confirma; si no, es otro dispositivo.
        TargetId? displaced = null;
        if (owner.Value is null)
        {
            var existing = targets.FirstOrDefault(t => t.Value.Connected && Paths.Comparer.Equals(t.Value.Root, root));
            if (existing.Value is { } there)
            {
                if (IsSameDevice(there, marker, identity)) return new(Arrival.Same, existing.Key);
                displaced = existing.Key;
            }
        }

        // 3. Sin marca: por identidad y ficheros presentes, solo desconectados que nunca tuvieron marca.
        List<TargetId> candidates = marker is null && !identity.IsEmpty
            ? [.. evidenced.Where(id => targets.TryGetValue(id, out var t) && IsCandidate(t, identity))]
            : [];
        if (candidates.Count == 1) return new(Arrival.Back, candidates[0], ReconnectHow.Identity, displaced);

        // 4. Nuevo. Con la marca válida de una sesión que este motor no tiene, sigue con ella.
        var twin = owner.Value is not null ? owner.Key
            : identity.IsEmpty ? (TargetId?)null
            : targets.Where(t => t.Value.Connected && t.Key != displaced && t.Value.Identity.Matches(identity)).Select(t => (TargetId?)t.Key).FirstOrDefault();
        return new(Arrival.New,
            Displaced: displaced,
            Adopt: markerValid && owner.Value is null ? marker : null,
            Candidates: candidates.Count > 1 ? candidates : null,
            Twin: twin);
    }

    /// <summary>Puede ser el dispositivo que llega sin marca, por su identidad (luego hacen falta sus ficheros).</summary>
    public static bool IsCandidate(RegisteredTarget target, DeviceIdentity identity) =>
        !target.Connected && !HadMarker(target) && target.Identity.Matches(identity);

    /// <summary>La sesión tuvo marca en su dispositivo: solo se la reconoce por ella.</summary>
    public static bool HadMarker(RegisteredTarget target) => target.Config.SessionMarker && target.MarkerEver;

    /// <summary>
    /// El disco de esa raíz es el de <paramref name="existing"/>: si le dejó su marca, solo si la trae; si
    /// no, por identidad (sin identidad no hay con qué dudar).
    /// </summary>
    private static bool IsSameDevice(RegisteredTarget existing, Guid? marker, DeviceIdentity identity)
    {
        if (existing.MarkerOnDisk || (marker is not null && existing.MarkerEver)) return marker == existing.Session;
        return identity.IsEmpty || existing.Identity.IsEmpty || existing.Identity.Matches(identity);
    }
}
