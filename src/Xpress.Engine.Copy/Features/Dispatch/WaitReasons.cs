using Xpress.Engine.Copy.Features.Watchdog;

namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>Por qué espera lo que está en cola. Lo que no tiene razón tendría que haber empezado: el vigilante lo mira.</summary>
internal sealed class WaitReasons(DispatchState state)
{
    public void Tell(Stock stock)
    {
        var reading = state.Reads.Values.Select(r => r.Volume).ToHashSet(Paths.Comparer);
        foreach (var (id, waiting) in state.Transfers)
        {
            if (!state.Running.Contains(id) && state.IsQueued(waiting) && HasReason(waiting, reading))
            {
                stock.Waits(id);
            }
        }
    }

    private bool HasReason(Waiting waiting, HashSet<string> reading)
    {
        var slot = state.Targets[waiting.Info.TargetId];
        return !slot.IsFree                                          // parado, o con algo entre manos
            || !state.CanRead(waiting.Volume)                        // su origen, en pausa
            || (waiting.Route == Route.Shared && (reading.Contains(waiting.Volume) || state.Reserved > 0 || !state.IsLineFree(waiting.Volume)));   // el lector o la RAM, ocupados
    }
}
