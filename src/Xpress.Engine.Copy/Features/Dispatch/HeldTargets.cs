using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Pipeline;

namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>
/// Los destinos parados con algo a medias que estorban a los demás: retienen su lector o la RAM que otros necesitan. Se les da un momento
/// (<see cref="Grace"/>) y, si siguen parados y aún hace falta, se les hace soltar lo leído.
/// </summary>
internal sealed class HeldTargets(DispatchState state, ReaderTurns readers)
{
    /// <summary>Lo que se deja a un destino parado antes de hacerle soltar lo leído: borrar algo suele ser un momento.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

    private readonly HashSet<TargetId> _asked = [];

    /// <summary>Los parados a los que espera un lector: se quedan en su byte mientras nadie más lo necesite.</summary>
    private readonly HashSet<TargetId> _awaited = [];

    /// <summary>Un lector espera a este, que está parado.</summary>
    public void Awaits(TargetId id, Turn turn)
    {
        _awaited.Add(id);
        AskForReaders(turn);
    }

    /// <summary>Pide que suelten a los que estorban ahora, por su lector o por la RAM.</summary>
    public void AskAll(Turn turn)
    {
        AskForReaders(turn);
        if (!readers.NeedsRam)
        {
            return;
        }

        foreach (var (id, slot) in state.Targets)
        {
            if (slot.Lanes > 0 && state.IsHeld(id))
            {
                AskForWay(id, forRam: true, turn);
            }
        }
    }

    /// <summary>Pasó su momento: suelta lo leído, si sigue parado y aún hace falta.</summary>
    public void LetGo(MakeWayDue due, Turn turn)
    {
        _asked.Remove(due.Target);
        if (!state.IsHeld(due.Target) || !(due.ForRam ? readers.NeedsRam : readers.IsWanted(due.Target)))
        {
            return;
        }

        _awaited.Remove(due.Target);
        // Una pausa puede durar horas: si estorba, se corta y vuelve a la cola. Quien borra acaba enseguida: no se corta nunca.
        turn.Run(new MakeWay(due.Target, due.ForRam, Keep: state.IsTouched(due.Target)));
    }

    /// <summary>De los parados a los que espera un lector, estorban los que lo tienen y alguien más lo necesita ahora.</summary>
    private void AskForReaders(Turn turn)
    {
        if (_awaited.Count == 0)
        {
            return;
        }

        _awaited.RemoveWhere(id => !state.IsHeld(id));
        foreach (var id in _awaited)
        {
            if (readers.IsWanted(id))
            {
                AskForWay(id, forRam: false, turn);
            }
        }
    }

    /// <summary>Un destino parado estorba a los demás de su lectura. Lo que lee uno aislado para sí, no.</summary>
    private void AskForWay(TargetId id, bool forRam, Turn turn)
    {
        if (state.Targets.TryGetValue(id, out var slot) && (slot.Config.Read != ReadMode.Isolated || slot.Lanes > 0) && _asked.Add(id))
        {
            turn.After(Grace, new MakeWayDue(id, forRam));
        }
    }
}
