using Xpress.Engine.Copy.Features.Connection;

namespace Xpress.Engine.Copy;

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

/// <summary>El aparato que llega.</summary>
/// <param name="Marker">La sesión de su marca.</param>
/// <param name="MarkerValid">Esa marca aún vale para seguir con una sesión que este motor no tiene.</param>
internal sealed record Newcomer(string Root, Guid? Marker, bool MarkerValid, DeviceIdentity Identity)
{
    /// <summary>El destino de su marca figura en otra raíz, y ya no está allí.</summary>
    public bool Moved { get; init; }

    /// <summary>El destino de su marca está en otra raíz, y es este mismo por otro camino.</summary>
    public bool IsSame { get; init; }

    /// <summary>Trae una marca estropeada: es de una copia nuestra, no se sabe de cuál.</summary>
    public bool Damaged { get; init; }

    /// <summary>Los destinos con ficheros suyos en él.</summary>
    public IReadOnlyCollection<TargetId> Evidenced { get; init; } = [];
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

/// <summary>Qué hacer con un destino tras mirarlo.</summary>
internal enum Verdict
{
    /// <summary>Nada cambia.</summary>
    Keep,

    /// <summary>Se desconectó (o su ruta la ocupa otro dispositivo).</summary>
    Disconnect,

    /// <summary>Volvió y es él: por su marca.</summary>
    BackByMarker,

    /// <summary>Volvió y es él: nunca tuvo marca, y sus ficheros están.</summary>
    BackByPath,
}

/// <summary>
/// La puerta: la única que reconoce un aparato, al llegar uno y al volver a mirar los que ya están. Pura. La marca que
/// lleva escrita manda: es ese destino, con certeza. Sin marca, solo destinos desconectados que nunca la tuvieron, por
/// sus datos y con ficheros suyos presentes; si son varios, no se adivina. Ante la duda, no es él. Uno sin marca con un
/// dato que solo tiene él (<see cref="DeviceIdentity.Unique"/>) no deja duda.
/// </summary>
internal static class TargetDoor
{
    public static Registration Decide(IReadOnlyDictionary<TargetId, Target> targets, Newcomer device)
    {
        var (root, marker, markerValid, identity) = device;
        // 1. Su marca: es ese destino. Desconectado, vuelve (esté donde esté); conectado en esa raíz, es él. Si figura en
        //    otra y ya no está allí, es que volvió antes de que nadie notara que se fue.
        var owner = marker is { } session ? targets.FirstOrDefault(t => t.Value.IsKnownBy(session)) : default;
        if (owner.Value is { IsConnected: false })
        {
            return new(Arrival.Back, owner.Key, ReconnectHow.Marker);
        }

        if (owner.Value is not null && device.Moved)
        {
            return new(Arrival.Back, owner.Key, ReconnectHow.Marker, Displaced: owner.Key);
        }

        if (owner.Value is { } found && (device.IsSame || Paths.Comparer.Equals(found.Device.Root, root)))
        {
            return new(Arrival.Same, owner.Key);
        }

        // 2. Un destino conectado en esa raíz: solo es él si el disco lo confirma; si no, es otro dispositivo.
        TargetId? displaced = null;
        if (owner.Value is null)
        {
            var existing = targets.FirstOrDefault(t => t.Value.IsConnected && Paths.Comparer.Equals(t.Value.Device.Root, root));
            if (existing.Value is { } there)
            {
                if (IsSameDevice(there, marker, identity))
                {
                    return new(Arrival.Same, existing.Key);
                }

                displaced = existing.Key;
            }
        }

        // 3. Sin marca, un dato que solo tiene él: es ese, aunque se fuera sin nada copiado. Si hubiera dos, el que tiene trabajo.
        var sure = targets.Where(t => marker is null && !t.Value.IsConnected && t.Value.Device.Data.Identity.IsSurely(identity)).OrderBy(t => t.Value.Work.IsEmpty).FirstOrDefault();
        if (sure.Value is not null)
        {
            return new(Arrival.Back, sure.Key, ReconnectHow.Identity, displaced);
        }

        // 4. Sin marca: por identidad y ficheros presentes, solo desconectados que nunca la tuvieron, o que la traen estropeada.
        List<TargetId> candidates = marker is null && !identity.IsEmpty
            ? [.. device.Evidenced.Where(id => targets.TryGetValue(id, out var t) && IsCandidate(t, identity, device.Damaged))]
            : [];
        if (candidates.Count == 1)
        {
            return new(Arrival.Back, candidates[0], ReconnectHow.Identity, displaced);
        }

        // 5. Nuevo. Con la marca válida de una sesión que este motor no tiene, sigue con ella.
        var twin = owner.Value is not null ? owner.Key
            : identity.IsEmpty ? (TargetId?)null
            : targets.Where(t => t.Value.IsConnected && t.Key != displaced && t.Value.Device.Data.Identity.Matches(identity)).Select(t => (TargetId?)t.Key).FirstOrDefault();
        return new(Arrival.New,
            Displaced: displaced,
            Adopt: markerValid && owner.Value is null ? marker : null,
            Candidates: candidates.Count > 1 ? candidates : null,
            Twin: twin);
    }

    /// <summary>Puede ser el dispositivo que llega sin marca, por su identidad (luego hacen falta sus ficheros).</summary>
    public static bool IsCandidate(Target target, DeviceIdentity identity, bool damaged = false) =>
        !target.IsConnected && (damaged || !target.OnlyByMark) && target.Device.Data.Identity.Matches(identity);

    /// <summary>
    /// El disco de esa raíz es el de <paramref name="existing"/>: si le dejó su marca, solo si la trae; si
    /// no, por identidad (sin identidad no hay con qué dudar).
    /// </summary>
    private static bool IsSameDevice(Target existing, Guid? marker, DeviceIdentity identity)
    {
        if (marker is null && existing.Device.Data.Identity.IsSurely(identity))
        {
            return true;
        }

        if (existing.Marked is not null || (marker is not null && existing.Mark.WasEver))
        {
            return marker is { } its && existing.IsKnownBy(its);
        }

        return identity.IsEmpty || existing.Device.Data.Identity.IsEmpty || existing.Device.Data.Identity.Matches(identity);
    }

    // ───────── los que ya están ─────────

    /// <summary>Con la marca ausente tantas vueltas seguidas, se da por otro dispositivo.</summary>
    public const int MissingMarkerLimit = 2;

    /// <summary>
    /// Qué hacer con un destino después de mirarlo. Nunca se da por vuelto sin certeza: su marca, o (si nunca pudo
    /// tenerla) ficheros suyos presentes.
    /// </summary>
    public static Verdict Judge(Target target, TargetSeen seen)
    {
        if (seen.Root == RootAnswer.Unknown)
        {
            return Verdict.Keep;
        }

        if (target.IsConnected)
        {
            if (seen.Root == RootAnswer.Gone)
            {
                return Verdict.Disconnect;
            }
            // Uno ocupado que no deja leer no es uno sin marca: ni cuenta ni se da por otro.
            if (target.Marked is null || !seen.MarkerRead || (seen.Marker is { } its && target.IsKnownBy(its)))
            {
                return Verdict.Keep;
            }

            if (seen.Marker is not null)
            {
                return Verdict.Disconnect;   // otro dispositivo en su ruta
            }

            // Uno que no puede ser otro sigue siendo él aunque le borren la marca.
            return !target.Device.Data.Identity.IsUnique && target.Mark.Missing >= MissingMarkerLimit ? Verdict.Disconnect : Verdict.Keep;
        }
        if (seen.Root == RootAnswer.Gone || !seen.MarkerRead)
        {
            return Verdict.Keep;
        }

        if (seen.Marker == target.Session)
        {
            return Verdict.BackByMarker;
        }

        return seen.Marker is null && (!target.Mark.WasEver || seen.Damaged) && seen.Evidence ? Verdict.BackByPath : Verdict.Keep;
    }

    /// <summary>Cuenta las vueltas seguidas sin su marca (se mira solo si la dejó y se pudo leer).</summary>
    public static int Missing(Target target, TargetSeen seen) =>
        !target.IsConnected || target.Marked is null || seen.Root != RootAnswer.There || !seen.MarkerRead ? target.Mark.Missing
        : seen.Marker is null ? target.Mark.Missing + 1 : 0;
}
