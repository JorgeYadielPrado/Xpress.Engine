using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Pipeline;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// El turno de cada lector compartido: qué fichero lee ahora y para quién. Reglas que nunca se rompen aquí:
/// <list type="bullet">
/// <item>un disco nunca tiene dos lecturas compartidas a la vez;</item>
/// <item>un destino nunca está en dos lecturas a la vez;</item>
/// <item>un destino con su RAM llena no entra en la lectura siguiente: no frena a los demás, y ese fichero lo
/// leerá después para él;</item>
/// <item>una lectura reserva su RAM antes de empezar (<see cref="ReadRamRules"/>) y no empieza si no cabe;</item>
/// <item>con la RAM limitada, un destino recibe un fichero cada vez.</item>
/// </list>
/// </summary>
internal sealed class ReaderTurns(DispatchState state, int chunk)
{
    private long _lastRead;

    public void Run(Turn turn)
    {
        foreach (var (name, volume) in state.Volumes)
            while (state.Reads.Values.All(r => !Paths.Comparer.Equals(r.Disk, name)) && TryRead(name, volume, turn)) { }
    }

    /// <summary>
    /// Elige entre lo primero que espera cada destino que puede recibir (<see cref="PickRules"/>). Si lo elegido no
    /// cabe en la RAM, espera: nada de detrás lo adelanta en este volumen.
    /// </summary>
    private bool TryRead(string disk, VolumeQueue volume, Turn turn)
    {
        var seen = new HashSet<SourceEntry>();
        ReadOption? best = null;
        foreach (var (id, slot) in state.Targets)
        {
            if (!CanJoin(slot)) continue;
            foreach (var entry in volume.FirstOf(id, PickRules.Window))
                if (seen.Add(entry) && Option(entry) is { Ready: > 0 } option && (best is not { } current || PickRules.Beats(option, current)))
                    best = option;
        }
        return best is { } chosen && Start(disk, chosen.Entry, turn);
    }

    private ReadOption Option(SourceEntry entry)
    {
        int ready = 0, total = 0, priority = int.MinValue;
        foreach (var member in entry.Members)
        {
            if (state.Transfers[member.Id].Route != Route.Shared) continue;
            total++;
            var slot = state.Targets[member.Target];
            if (!CanJoin(slot)) continue;
            ready++;
            priority = Math.Max(priority, slot.Priority);
        }
        return new ReadOption(entry, priority, ready == total, ready);
    }

    private bool CanJoin(TargetSlot slot) =>
        slot.IsFree || (slot.CanStart && !slot.Busy && !slot.InRead && !state.Memory.LimitRam && slot.LaneBytes < CapOf(slot));

    private long CapOf(TargetSlot slot) => state.Memory.CapOf(slot.Config, chunk);

    private bool Start(string disk, SourceEntry entry, Turn turn)
    {
        var joining = entry.Members
            .Where(m => state.Transfers[m.Id].Route == Route.Shared && CanJoin(state.Targets[m.Target]))
            // Un destino, un carril por lectura: el mismo origen a dos rutas suyas va en dos lecturas. Escribe
            // de una en una, así que el segundo carril se llenaría esperando al primero, el lector esperaría a
            // que se vaciara, y el primero al lector: colgados los tres.
            .DistinctBy(m => m.Target)
            .Select(m => (Waiting: state.Transfers[m.Id], Slot: state.Targets[m.Target]))
            .ToList();
        var caps = joining.Select(j => CapOf(j.Slot)).ToList();
        if (ReadRamRules.Plan(state.Memory, chunk, state.FreeRam, state.Reserved, entry.Length, caps) is not { } plan) return false;

        var read = new ActiveRead(++_lastRead, disk, plan.Budget, [.. joining.Select(j => j.Waiting.Info.TargetId)]);
        state.Reads[read.Id] = read;
        state.Reserved += plan.Budget;
        var lanes = new List<LaneSpec>();
        foreach (var (waiting, slot) in joining)
        {
            var info = waiting.Info;
            state.Dequeue(waiting);
            state.Running.Add(info.Id);
            state.LaneReads[info.Id] = read;
            slot.InRead = true;
            slot.Lanes++;
            slot.LaneBytes += info.Length;
            lanes.Add(new LaneSpec(info.Id, info.TargetId, slot.Root, info.DestinationPath, plan.Lanes[lanes.Count]));
            turn.Publish(new TransferStarted(info));
        }
        turn.Run(new ReadShared(read.Id, disk, entry.Path, entry.Length, lanes, plan.Budget, state.Memory.KeepFreeRam));
        return true;
    }

    /// <summary>El lector acabó su fichero: sus destinos pueden entrar en otra lectura.</summary>
    public void Done(long id)
    {
        if (!state.Reads.Remove(id, out var read)) return;
        foreach (var target in read.Targets) state.Targets[target].InRead = false;
        read.ReadDone = true;
        Return(read);
    }

    /// <summary>Una transferencia dejó su carril.</summary>
    public void LaneClosed(TransferInfo info, TargetSlot slot)
    {
        slot.Lanes--;
        slot.LaneBytes -= info.Length;
        if (!state.LaneReads.Remove(info.Id, out var read)) return;
        read.OpenLanes--;
        Return(read);
    }

    /// <summary>Acabó el lector y acabaron sus carriles: sus trozos ya volvieron y su RAM queda libre.</summary>
    private void Return(ActiveRead read)
    {
        if (read.ReadDone && read.OpenLanes == 0) state.Reserved -= read.Budget;
    }
}
