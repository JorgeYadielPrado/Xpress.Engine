using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>
/// El turno de cada lector compartido: qué fichero lee ahora y para quién. Reglas que nunca se rompen aquí:
/// <list type="bullet">
/// <item>un disco nunca tiene más lecturas compartidas a la vez de las que se pidieron: una, si no se pidió más;</item>
/// <item>de un disco en pausa no empieza ninguna;</item>
/// <item>de un celular no se lee mientras se copia a él, ni al revés: solo hace una cosa a la vez;</item>
/// <item>un destino nunca está en dos lecturas a la vez;</item>
/// <item>un destino con su RAM llena no entra en la lectura siguiente: no frena a los demás, y ese fichero lo
/// leerá después para él;</item>
/// <item>una lectura reserva su RAM antes de empezar (<see cref="ReadRamRules"/>) y no empieza si no cabe;</item>
/// <item>mientras a un destino le quede sitio en su RAM, sigue recibiendo ficheros, aunque esté escribiendo: se empieza a leer
/// para quien tiene sitio en la suya, y se suman los que lo tienen contando la extra.</item>
/// </list>
/// </summary>
internal sealed class ReaderTurns(DispatchState state, int chunk)
{
    private long _lastRead;

    /// <summary>La última vez, algo no empezó por falta de RAM.</summary>
    public bool NeedsRam { get; private set; }

    public void Run(Turn turn)
    {
        NeedsRam = false;
        // Primero cada disco lo suyo; luego, si le queda sitio, ayuda a otros.
        foreach (var (name, volume) in state.Volumes)
        {
            Serve(new ReadPath(name, volume, name, null), turn);
        }

        foreach (var (name, volume) in state.Volumes)
        {
            foreach (var (disk, files) in state.Reader(name).Helpers)
            {
                Serve(new ReadPath(name, volume, disk, files), turn);
            }
        }
    }

    /// <summary>De qué cola se lee y con qué disco. <paramref name="Has"/>: lo que tiene, si es uno que ayuda.</summary>
    private readonly record struct ReadPath(string Name, VolumeQueue Queue, string Disk, IReadOnlyDictionary<string, SourceFile>? Has);

    private void Serve(ReadPath from, Turn turn)
    {
        if (!state.WantsReading(from.Name) || !state.CanRead(from.Disk))
        {
            return;
        }

        var atOnce = state.Reader(from.Name).Parallel;
        while (state.IsLineFree(from.Disk) && state.Reads.Values.Count(r => Paths.Comparer.Equals(r.Disk, from.Disk)) is var busy && busy < atOnce)
        {
            // Una lectura de más (un disco que ayuda, o la segunda del mismo) solo sirve a quien no tiene nada en RAM
            // que escribir: para los demás, leer doble es gastar RAM y mover el cabezal.
            var extra = busy > 0 || from.Has is not null;
            if (!TryRead(from, slot => slot.CanReceive && (!extra || slot.LaneBytes == 0), turn))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Elige entre lo primero que espera cada destino que puede recibir (<see cref="PickRules"/>). Si lo elegido no
    /// cabe en la RAM, espera: nada de detrás lo adelanta en este volumen.
    /// </summary>
    private bool TryRead(ReadPath from, Func<TargetSlot, bool> isReady, Turn turn)
    {
        var seen = new HashSet<SourceEntry>();
        ReadOption? best = null;
        foreach (var (id, slot) in state.Targets)
        {
            if (!isReady(slot) || !HasRoom(slot))
            {
                continue;   // quien solo cabe con la extra no la empieza
            }

            foreach (var entry in from.Queue.FirstOf(id, from.Has is null ? PickRules.Window : PickRules.HelperWindow))
            {
                if (seen.Add(entry) && from.Has?.ContainsKey(entry.Path) != false
                    && Option(entry, isReady) is { Ready: > 0 } option && (best is not { } current || PickRules.Beats(option, current)))
                {
                    best = option;
                }
            }
        }
        return best is { } chosen && Start(from, chosen.Entry, isReady, turn);
    }

    private ReadOption Option(SourceEntry entry, Func<TargetSlot, bool> isReady)
    {
        int ready = 0, total = 0, priority = int.MinValue;
        foreach (var member in entry.Members)
        {
            if (state.Transfers[member.Id].Route != Route.Shared)
            {
                continue;
            }
            // Los destinos se preparan a la vez y cada uno acaba cuando le toca: empezar con el primero sería leer el
            // fichero otra vez para los demás.
            if (state.IsAboutToStart(member.Target))
            {
                return default;
            }

            var slot = state.Targets[member.Target];
            if (!isReady(slot))
            {
                continue;   // parado o en otra lectura: no cuenta, ni para dejar el fichero atrás
            }

            total++;
            if (!Fits(slot))
            {
                continue;
            }

            ready++;
            priority = Math.Max(priority, slot.Priority);
        }
        return new ReadOption(entry, priority, ready == total, ready);
    }

    /// <summary>Tiene sitio en su RAM: se empieza una lectura para él. Que esté copiando un pequeño suyo no cuenta.</summary>
    private bool HasRoom(TargetSlot slot) => slot.LaneBytes < state.Memory.RamOf(slot.Config, chunk);

    /// <summary>Le cabe contando la extra: se suma a la que se empieza para otro.</summary>
    private bool Fits(TargetSlot slot) => slot.LaneBytes < CapOf(slot);

    /// <summary>Lo leído y sin escribir que puede tener.</summary>
    public long CapOf(TargetSlot slot) => state.Memory.CapOf(slot.Config, chunk);

    /// <summary>
    /// Alguien más necesita un lector que está leyendo para ese destino: otro de su misma lectura que sigue escribiendo, u
    /// otro que espera algo de ese disco y puede recibirlo.
    /// </summary>
    public bool IsWanted(TargetId held)
    {
        foreach (var read in state.Reads.Values)
        {
            if (!read.Targets.Contains(held))
            {
                continue;
            }

            if (read.LanesLeft.Keys.Any(id => state.Transfers[id].Info.TargetId is var other && other != held && !state.IsHeld(other)))
            {
                return true;
            }

            foreach (var (volume, queue) in state.Volumes)
            {
                if ((Paths.Comparer.Equals(volume, read.Volume) || Paths.Comparer.Equals(volume, read.Disk))
                    && queue.Any(id => id != held && state.Targets[id] is { CanReceive: true } slot && HasRoom(slot) && WaitsForReader(queue, id)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>Lo primero que espera ahí ese destino le llega por el lector, no lo copia él.</summary>
    private bool WaitsForReader(VolumeQueue queue, TargetId target) =>
        queue.FirstOf(target, PickRules.Window).Any(e => e.Members.Exists(m => m.Target == target && state.Transfers[m.Id].Route == Route.Shared));

    private bool Start(ReadPath from, SourceEntry entry, Func<TargetSlot, bool> isReady, Turn turn)
    {
        var joining = entry.Members
            .Where(m => state.Transfers[m.Id].Route == Route.Shared && isReady(state.Targets[m.Target]) && Fits(state.Targets[m.Target]))
            // Un destino, un carril por lectura: el mismo origen a dos rutas suyas va en dos lecturas. Escribe
            // de una en una, así que el segundo carril se llenaría esperando al primero, el lector esperaría a
            // que se vaciara, y el primero al lector: colgados los tres.
            .DistinctBy(m => m.Target)
            .Select(m => (Waiting: state.Transfers[m.Id], Slot: state.Targets[m.Target]))
            .ToList();
        var caps = joining.Select(j => CapOf(j.Slot)).ToList();
        if (ReadRamRules.Plan(state.Memory, chunk, state.FreeRam, state.Reserved, entry.Length - entry.From, caps) is not { } plan)
        {
            NeedsRam = true;
            return false;
        }

        var read = new ActiveRead(++_lastRead, (from.Name, entry.Path), from.Disk, plan.Budget, [.. joining.Select(j => j.Waiting.Info.TargetId)]);
        state.Reads[read.Id] = read;
        turn.Publish(new ReadBegan(read.Id, read.Volume, read.Disk, read.Path, entry.Length, read.Targets, entry.From));
        state.Reserved += plan.Budget;
        var lanes = new List<LaneSpec>();
        foreach (var (waiting, slot) in joining)
        {
            var info = waiting.Info;
            state.Dequeue(waiting);
            state.Running.Add(info.Id);
            state.LaneReads[info.Id] = read;
            read.LanesLeft[info.Id] = waiting.Left;
            slot.InRead = true;
            slot.Lanes++;
            slot.LaneBytes += waiting.Left;
            lanes.Add(new LaneSpec(info.Id, info.TargetId, state.RootOf(info.TargetId), info.DestinationPath, plan.Lanes[lanes.Count],
                state.WriteOf(info), state.Memory.LimitRam ? CapOf(slot) : null, entry.From));
            turn.Publish(new TransferStarted(info, entry.From));
        }
        // Parar a mitad por la RAM del sistema, solo si se pidió limitarla: si no, basta lo que se reservó al empezar.
        var keepFree = state.Memory.LimitRam ? state.Memory.KeepFreeRam : 0;
        turn.Run(from.Has is { } has
            ? new ReadShared(read.Id, from.Disk, has[entry.Path].FullPath, entry.Length, lanes, plan.Budget, keepFree, entry.LastWriteUtc, entry.From)
            : new ReadShared(read.Id, from.Disk, entry.Path, entry.Length, lanes, plan.Budget, keepFree, From: entry.From));
        return true;
    }

    /// <summary>
    /// El lector acabó su fichero: sus destinos pueden entrar en otra lectura. Lo que no pudo leer uno que ayuda no se
    /// le vuelve a pedir.
    /// </summary>
    public ActiveRead? Done(long id, bool failed, Turn turn)
    {
        if (!state.Reads.Remove(id, out var read))
        {
            return null;
        }

        turn.Publish(new ReadEnded(id, Worked: !failed));
        foreach (var target in read.Targets)
        {
            state.Targets[target].InRead = false;
        }

        read.ReadDone = true;
        Return(read);
        if (failed && read.Helped && state.Reader(read.Volume).Helpers.TryGetValue(read.Disk, out var has))
        {
            has.Remove(read.Path);
        }

        return read;
    }

    /// <summary>Un carril escribió un trozo: ese sitio ya vale para recibir más.</summary>
    public void Wrote(TransferId id, TargetSlot slot, int bytes)
    {
        if (!state.LaneReads.TryGetValue(id, out var read))
        {
            return;
        }

        var left = Math.Min(bytes, read.LanesLeft[id]);
        read.LanesLeft[id] -= left;
        slot.LaneBytes -= left;
        Return(read);
    }

    /// <summary>Lo que se está leyendo mide otra cosa que al planificarlo.</summary>
    public void Resized(TransferResized fact, TargetSlot slot)
    {
        if (!state.LaneReads.TryGetValue(fact.Transfer.Id, out var read))
        {
            return;
        }

        var left = read.LanesLeft[fact.Transfer.Id];
        var now = Math.Max(0, left + fact.Transfer.Length - fact.Before);
        read.LanesLeft[fact.Transfer.Id] = now;
        slot.LaneBytes += now - left;
    }

    /// <summary>Una transferencia dejó su carril.</summary>
    public void LaneClosed(TransferInfo info, TargetSlot slot)
    {
        slot.Lanes--;
        if (!state.LaneReads.Remove(info.Id, out var read) || !read.LanesLeft.Remove(info.Id, out var left))
        {
            return;
        }

        slot.LaneBytes -= left;
        Return(read);
    }

    /// <summary>
    /// Con el fichero ya leído, solo ocupa lo que le falta al carril más atrasado (los trozos son los mismos para todos): lo
    /// demás se devuelve.
    /// </summary>
    private void Return(ActiveRead read)
    {
        if (!read.ReadDone)
        {
            return;
        }

        var needed = (int)Math.Min(read.Budget, (read.LanesLeft.Values.DefaultIfEmpty(0).Max() + chunk - 1) / chunk);
        state.Reserved -= read.Budget - needed;
        read.Budget = needed;
    }
}
