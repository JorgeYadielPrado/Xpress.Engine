using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>
/// Un volumen de origen bajo sospecha tras un error de red: una sola sonda para todos sus ficheros.
/// Mientras se mira, sus fallos esperan; si está caído, esperan a que vuelva sin gastar intentos.
/// </summary>
internal sealed class SourceWatch
{
    /// <summary>Los fallos de red de este volumen que esperan a saber qué se cayó (o a que vuelva).</summary>
    public List<AttemptFailed> Held { get; } = [];

    /// <summary>La sonda dijo que no responde.</summary>
    public bool Down { get; set; }

    /// <summary>Desde cuándo está caído: pasado el límite, los fallos cuentan como intento.</summary>
    public DateTimeOffset Since { get; set; }

    /// <summary>Hay una sonda en curso.</summary>
    public bool Probing { get; set; }
}
