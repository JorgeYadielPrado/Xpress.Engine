using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>
/// El turno de cada destino que copia por su cuenta: los pequeños de cada uno (copia directa) y todo lo de un destino
/// aislado. De uno en uno, y nunca mientras escribe algo de una lectura compartida.
/// </summary>
internal sealed class TargetTurns(DispatchState state)
{
    public void Run(Turn turn)
    {
        foreach (var (id, slot) in state.Targets)
        {
            if (!slot.IsFree)
            {
                continue;
            }

            var next = slot.Config.Read == ReadMode.Isolated ? slot.Own.Next(state.CanRead) : NextSmall(id);
            if (next is { } found)
            {
                Start(state.Transfers[found], slot, turn);
            }
        }
    }

    /// <summary>De lo primero que espera en cada volumen, el pequeño que va antes.</summary>
    private TransferId? NextSmall(TargetId target)
    {
        (SourceEntry Entry, TransferId Id)? best = null;
        foreach (var (_, volume) in state.Volumes.Where(v => state.CanRead(v.Key)))
        {
            foreach (var entry in volume.FirstOf(target, PickRules.Window))
            {
                if (best is { } current && PickRules.CompareDirect(entry, current.Entry) >= 0)
                {
                    continue;
                }

                var mine = entry.Members.Find(m => m.Target == target && state.Transfers[m.Id].Route == Route.Direct);
                if (mine != default)
                {
                    best = (entry, mine.Id);
                }
            }
        }

        return best?.Id;
    }

    private void Start(Waiting waiting, TargetSlot slot, Turn turn)
    {
        var info = waiting.Info;
        state.Dequeue(waiting);
        state.Running.Add(info.Id);
        slot.Busy = true;
        turn.Publish(new TransferStarted(info));
        var root = state.RootOf(info.TargetId);
        turn.Run(waiting.Route == Route.Isolated
            ? new CopyIsolated(info.Id, info.TargetId, root, info.SourcePath, info.DestinationPath, info.Length, slot.Config.Isolated, state.WriteOf(info))
            : new WriteFile(info.Id, info.TargetId, root, info.SourcePath, info.DestinationPath, info.Length));
    }
}
