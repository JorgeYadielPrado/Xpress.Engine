using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Failures;

/// <summary>Un origen al que se mira porque algo suyo falló.</summary>
internal sealed class SourceWatch
{
    /// <summary>Los fallos de este volumen que esperan a saber si está (o a que vuelva).</summary>
    public List<AttemptFailed> Held { get; } = [];

    /// <summary>La sonda dijo que no está.</summary>
    public bool Down { get; set; }

    /// <summary>Hay una sonda en curso.</summary>
    public bool Probing { get; set; }
}
