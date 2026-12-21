using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Pause;
using Xpress.Engine.Copy.Next.Features.Pipeline;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// Decide qué se copia ahora y cómo (plan §3.3, «Pipeline»): los pequeños los copia cada destino por su
/// cuenta, de uno en uno; los demás, el lector de su volumen de origen, una sola vez para todos los
/// destinos listos; un destino aislado, por su lado. Reglas que nunca se rompen aquí:
/// <list type="bullet">
/// <item>un volumen nunca tiene dos lecturas compartidas a la vez;</item>
/// <item>un destino nunca está en dos lecturas a la vez ni copia dos ficheros suyos a la vez;</item>
/// <item>un destino con su RAM llena no entra en la lectura siguiente: no frena a los demás, y ese
/// fichero lo leerá después para él;</item>
/// <item>una lectura reserva su RAM antes de empezar (<see cref="ReadRamRules"/>) y no empieza si no cabe;</item>
/// <item>con la RAM limitada, un destino recibe un fichero cada vez por el lector compartido.</item>
/// </list>
/// </summary>
internal sealed class DispatchFeature(MemoryProfile memory, int chunk)
{
    /// <summary>Cuántas entradas de la cola de un volumen se miran al elegir: elegir no recorre la cola entera.</summary>
    internal const int Window = 64;

    private readonly DispatchState _state = new();
    private long? _freeRam;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _state.Targets[f.Id] = new TargetSlot(f.Root, f.Config));
        routes.Fact<TransfersQueued>(OnQueued);
        routes.Fact<TransferEnded>(OnEnded);
        routes.Command<SharedReadDone>(OnReadDone);
        routes.Fact<FreeRamChanged>((f, _) => _freeRam = f.Bytes);
        routes.Fact<TargetGateChanged>((f, turn) =>
        {
            if (!_state.Targets.TryGetValue(f.Target, out var slot)) return;
            slot.CanStart = f.CanStart;
            if (f.CanStart) Dispatch(turn);
        });
        routes.Fact<TransferRequeued>(OnRequeued);
        routes.Fact<MemoryChanged>((f, turn) =>
        {
            memory = f.Profile;
            Dispatch(turn);
        });
    }

    private void OnQueued(TransfersQueued fact, Turn turn)
    {
        foreach (var queued in fact.Transfers)
        {
            var info = queued.Transfer;
            var slot = _state.Targets[info.TargetId];
            var route = slot.Config.Read == ReadMode.Isolated ? Route.Isolated
                : slot.Config.CopiesDirect(info.Length) ? Route.Direct : Route.Shared;
            _state.Transfers[info.Id] = new Waiting(info, route, queued.Volume);
            if (route == Route.Isolated)
            {
                slot.Own.AddLast(info.Id);
                continue;
            }
            var volume = _state.VolumeOf(queued.Volume);
            var entry = volume.Add(info.SourcePath, info.Length, info.Id);
            entry.Members.Add(info.Id);
            _state.Places[info.Id] = (volume, entry);
        }
        Dispatch(turn);
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var id = fact.Transfer.Id;
        if (!_state.Transfers.Remove(id, out var waiting)) return;
        if (!_state.Running.Remove(id))
        {
            // Terminó sin empezar (cancelada o al cerrar): sale de su cola. La cola propia de un
            // aislado no admite quitar del medio: se salta al sacarla (ya no está en Transfers).
            if (_state.Places.Remove(id, out var place)) place.Volume.RemoveMember(place.Entry, id);
            return;
        }
        Free(waiting);
        Dispatch(turn);
    }

    /// <summary>
    /// Cortada por una pausa: deja libre lo que ocupaba y vuelve a esperar en su sitio. No empezará hasta
    /// que su destino pueda.
    /// </summary>
    private void OnRequeued(TransferRequeued fact, Turn turn)
    {
        var id = fact.Transfer.Id;
        if (!_state.Transfers.TryGetValue(id, out var waiting) || !_state.Running.Remove(id)) return;
        Free(waiting);
        var slot = _state.Targets[waiting.Info.TargetId];
        if (waiting.Route == Route.Isolated)
        {
            var node = slot.Own.First;
            while (node is not null && node.Value.Value < id.Value) node = node.Next;
            if (node is null) slot.Own.AddLast(id);
            else slot.Own.AddBefore(node, id);
        }
        else
        {
            var volume = _state.VolumeOf(waiting.Volume);
            var entry = volume.Return(waiting.Info.SourcePath, waiting.Info.Length, id, Window);
            entry.Members.Add(id);
            _state.Places[id] = (volume, entry);
        }
        Dispatch(turn);
    }

    /// <summary>Lo que ocupaba una transferencia que se estaba copiando: su carril (y la RAM de su lectura) o su turno.</summary>
    private void Free(Waiting waiting)
    {
        var slot = _state.Targets[waiting.Info.TargetId];
        if (waiting.Route == Route.Shared)
        {
            slot.Lanes--;
            slot.LaneBytes -= waiting.Info.Length;
            if (_state.LaneReads.Remove(waiting.Info.Id, out var read))
            {
                read.OpenLanes--;
                Return(read);
            }
        }
        else
        {
            slot.Busy = false;
        }
    }

    private void OnReadDone(SharedReadDone done, Turn turn)
    {
        var volume = _state.VolumeOf(done.Volume);
        volume.Reading = false;
        foreach (var target in volume.ReadingFor) _state.Targets[target].InRead = false;
        volume.ReadingFor.Clear();
        if (volume.Current is { } read)
        {
            read.ReadDone = true;
            Return(read);
            volume.Current = null;
        }
        Dispatch(turn);
    }

    /// <summary>Acabó el lector y acabaron sus carriles: sus trozos ya volvieron y su RAM queda libre.</summary>
    private void Return(ActiveRead read)
    {
        if (read.ReadDone && read.OpenLanes == 0) _state.Reserved -= read.Budget;
    }

    private void Dispatch(Turn turn)
    {
        foreach (var slot in _state.Targets.Values)
        {
            while (slot.CanStart && !slot.Busy && slot.Own.First is { } first)
            {
                slot.Own.RemoveFirst();
                if (_state.Transfers.TryGetValue(first.Value, out var waiting)) Start(waiting, slot, turn);
            }
        }
        foreach (var (name, volume) in _state.Volumes) Pick(name, volume, turn);
    }

    /// <summary>
    /// Mira las primeras entradas del volumen: arranca las copias directas de los destinos libres y, si
    /// el lector está libre, elige el fichero que leer: el primero que todos sus destinos pueden recibir
    /// ya y, si no hay ninguno, el primero que alguno puede recibir.
    /// </summary>
    private void Pick(string name, VolumeQueue volume, Turn turn)
    {
        // Con el lector ocupado solo se arrancan directas. Si la lectura elegida no cabe en la RAM, espera
        // ella: ninguna de detrás la adelanta en este volumen.
        SourceEntry? best = null;
        var bestComplete = false;
        var seen = 0;
        for (var node = volume.First; node is not null && seen < Window; seen++)
        {
            var entry = node.Value;
            node = node.Next;   // la entrada puede vaciarse y salir de la cola al arrancar sus directas
            StartDirect(volume, entry, turn);
            if (volume.Reading || bestComplete || entry.Members.Count == 0) continue;
            var (ready, total) = SharedReady(name, entry);
            if (ready == 0) continue;
            if (best is null || ready == total) (best, bestComplete) = (entry, ready == total);
        }
        if (best is not null) StartRead(name, volume, best, turn);
    }

    private void StartDirect(VolumeQueue volume, SourceEntry entry, Turn turn)
    {
        foreach (var id in entry.Members.ToList())
        {
            var waiting = _state.Transfers[id];
            var slot = _state.Targets[waiting.Info.TargetId];
            if (waiting.Route != Route.Direct || !slot.CanStart || slot.Busy || slot.InRead || slot.Lanes > 0) continue;
            _state.Places.Remove(id);
            volume.RemoveMember(entry, id);
            Start(waiting, slot, turn);
        }
    }

    private (int Ready, int Total) SharedReady(string volume, SourceEntry entry)
    {
        int ready = 0, total = 0;
        foreach (var id in entry.Members)
        {
            var waiting = _state.Transfers[id];
            if (waiting.Route != Route.Shared) continue;
            total++;
            if (CanJoinRead(_state.Targets[waiting.Info.TargetId], volume)) ready++;
        }
        return (ready, total);
    }

    private bool CanJoinRead(TargetSlot slot, string volume) =>
        slot.CanStart && !slot.Busy && !slot.InRead
        && (slot.Lanes == 0
            || (!memory.LimitRam && slot.LaneBytes < memory.CapOf(slot.Config, chunk)));

    private void StartRead(string name, VolumeQueue volume, SourceEntry entry, Turn turn)
    {
        var joining = entry.Members
            .Select(id => _state.Transfers[id])
            .Where(w => w.Route == Route.Shared && CanJoinRead(_state.Targets[w.Info.TargetId], name))
            .ToList();
        var caps = joining.Select(w => memory.CapOf(_state.Targets[w.Info.TargetId].Config, chunk)).ToList();
        if (ReadRamRules.Plan(memory, chunk, _freeRam, _state.Reserved, entry.Length, caps) is not { } plan) return;

        var read = new ActiveRead(plan.Budget, joining.Count);
        _state.Reserved += plan.Budget;
        var lanes = new List<LaneSpec>();
        for (var i = 0; i < joining.Count; i++)
        {
            var waiting = joining[i];
            var id = waiting.Info.Id;
            var slot = _state.Targets[waiting.Info.TargetId];
            _state.Places.Remove(id);
            volume.RemoveMember(entry, id);
            slot.InRead = true;
            slot.Lanes++;
            slot.LaneBytes += waiting.Info.Length;
            volume.ReadingFor.Add(waiting.Info.TargetId);
            _state.Running.Add(id);
            _state.LaneReads[id] = read;
            lanes.Add(new LaneSpec(id, waiting.Info.TargetId, slot.Root, waiting.Info.DestinationPath, plan.Lanes[i]));
            turn.Publish(new TransferStarted(waiting.Info));
        }
        volume.Reading = true;
        volume.Current = read;
        turn.Run(new ReadShared(name, entry.Path, entry.Length, lanes, plan.Budget, memory.KeepFreeRam));
    }

    private void Start(Waiting waiting, TargetSlot slot, Turn turn)
    {
        _state.Running.Add(waiting.Info.Id);
        slot.Busy = true;
        turn.Publish(new TransferStarted(waiting.Info));
        turn.Run(new WriteFile(waiting.Info.Id, waiting.Info.TargetId, slot.Root, waiting.Info.SourcePath, waiting.Info.DestinationPath));
    }
}
