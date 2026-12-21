namespace Xpress.Engine.Copy.Next.Features.Connection;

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
/// Decide sobre lo visto de un destino. Puro. Nunca se reengancha sin certeza: su marca, o (si nunca
/// pudo tenerla) ficheros de la sesión presentes. Ante la duda, no se reengancha.
/// </summary>
internal static class ConnectionRules
{
    /// <summary>Con la marca ausente tantas vueltas seguidas, se da por otro dispositivo.</summary>
    public const int MissingMarkerLimit = 2;

    /// <param name="missing">Vueltas seguidas sin su marca, ya contando esta.</param>
    public static Verdict Judge(bool connected, bool markerOnDisk, bool markerEver, Guid session, TargetSeen seen, int missing)
    {
        if (seen.Root == RootAnswer.Unknown) return Verdict.Keep;
        if (connected)
        {
            if (seen.Root == RootAnswer.Gone) return Verdict.Disconnect;
            // Uno ocupado que no deja leer no es uno sin marca: ni cuenta ni se da por otro.
            if (!markerOnDisk || !seen.MarkerRead || seen.Marker == session) return Verdict.Keep;
            if (seen.Marker is not null) return Verdict.Disconnect;   // otro dispositivo en su ruta
            return missing >= MissingMarkerLimit ? Verdict.Disconnect : Verdict.Keep;
        }
        if (seen.Root == RootAnswer.Gone || !seen.MarkerRead) return Verdict.Keep;
        if (seen.Marker == session) return Verdict.BackByMarker;
        return seen.Marker is null && !markerEver && seen.Evidence ? Verdict.BackByPath : Verdict.Keep;
    }

    /// <summary>Cuenta las vueltas seguidas sin su marca (se mira solo si la dejó y se pudo leer).</summary>
    public static int Missing(bool markerOnDisk, TargetSeen seen, int before) =>
        !markerOnDisk || seen.Root != RootAnswer.There || !seen.MarkerRead ? before
        : seen.Marker is null ? before + 1 : 0;
}
