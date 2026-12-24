namespace Xpress.Engine.Copy.Features.Move;

/// <summary>Lo que toca hacer con un origen que se mueve.</summary>
/// <param name="Remove">Se puede quitar (tras comprobarlo en el disco).</param>
/// <param name="Keep">Se queda, y por qué. Con ninguno de los dos, se espera.</param>
internal readonly record struct MoveDecision(bool Remove, ReasonCode? Keep)
{
    public static readonly MoveDecision Wait = new(false, null);
}

/// <summary>
/// Cuándo se puede quitar un origen. Puro: solo cuando todos sus destinos lo tienen y nadie más lo va a
/// leer. Ante la duda, se espera o se queda.
/// </summary>
internal static class MoveRules
{
    /// <param name="legs">Sus destinos, sin los cancelados enteros.</param>
    /// <param name="readers">Copias abiertas que aún lo leen (de cualquier tirada).</param>
    /// <param name="isOpen">Si hay una copia abierta hacia esa ruta de ese destino.</param>
    public static MoveDecision Decide(IReadOnlyCollection<MoveLeg> legs, int readers, Func<TargetId, string, bool> isOpen)
    {
        if (legs.Count == 0)
        {
            return new(false, ReasonCode.MoveIncomplete);   // nadie lo tiene
        }

        if (legs.FirstOrDefault(l => l.State == LegState.Lost) is { } lost)
        {
            return new(false, lost.Why);
        }

        if (readers > 0)
        {
            return MoveDecision.Wait;
        }

        var ready = legs.All(l => l.State == LegState.Done || (l.State == LegState.Behind && !isOpen(l.Target, l.Relative)));
        return ready ? new(true, null) : MoveDecision.Wait;
    }
}
