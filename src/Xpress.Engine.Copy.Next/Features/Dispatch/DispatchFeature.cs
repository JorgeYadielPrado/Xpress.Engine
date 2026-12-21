using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Memory;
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
/// <item>un destino solo encadena lecturas del mismo volumen; con la RAM limitada, ni eso: una a una.</item>
/// </list>
/// </summary>
internal sealed class DispatchFeature(MemoryProfile memory, int chunk)
{
    /// <summary>Cuántas entradas de la cola de un volumen se miran al elegir: elegir no recorre la cola entera.</summary>
    internal const int Window = 64;

    private readonly DispatchState _state = new();

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _state.Targets[f.Id] = new TargetSlot(f.Root, f.Config));
        routes.Fact<TransfersQueued>(OnQueued);
        routes.Fact<TransferEnded>(OnEnded);
        routes.Command<SharedReadDone>(OnReadDone);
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
            _state.Transfers[info.Id] = new Waiting(info, route);
            if (route == Route.Isolated)
            {
                slot.Own.Enqueue(info.Id);
                continue;
            }
            var volume = _state.VolumeOf(queued.Volume);
            var entry = volume.Add(info.SourcePath, info.Length);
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
        var slot = _state.Targets[waiting.Info.TargetId];
        if (waiting.Route == Route.Shared)
        {
            slot.Lanes--;
            slot.LaneBytes -= waiting.Info.Length;
            if (slot.Lanes == 0) slot.LaneVolume = null;
        }
        else
        {
            slot.Busy = false;
        }
        Dispatch(turn);
    }

    private void OnReadDone(SharedReadDone done, Turn turn)
    {
        var volume = _state.VolumeOf(done.Volume);
        volume.Reading = false;
        foreach (var target in volume.ReadingFor) _state.Targets[target].InRead = false;
        volume.ReadingFor.Clear();
        Dispatch(turn);
    }

    private void Dispatch(Turn turn)
    {
        foreach (var slot in _state.Targets.Values)
        {
            while (!slot.Busy && slot.Own.TryDequeue(out var next))
            {
                if (_state.Transfers.TryGetValue(next, out var waiting)) Start(waiting, slot, turn);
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
            if (waiting.Route != Route.Direct || slot.Busy || slot.InRead || slot.Lanes > 0) continue;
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
        !slot.Busy && !slot.InRead
        && (slot.Lanes == 0
            || (!memory.LimitRam && Paths.Comparer.Equals(slot.LaneVolume, volume) && slot.LaneBytes < memory.CapOf(slot.Config, chunk)));

    private void StartRead(string name, VolumeQueue volume, SourceEntry entry, Turn turn)
    {
        var lanes = new List<LaneSpec>();
        foreach (var id in entry.Members.ToList())
        {
            var waiting = _state.Transfers[id];
            var slot = _state.Targets[waiting.Info.TargetId];
            if (waiting.Route != Route.Shared || !CanJoinRead(slot, name)) continue;
            _state.Places.Remove(id);
            volume.RemoveMember(entry, id);
            slot.InRead = true;
            slot.Lanes++;
            slot.LaneBytes += waiting.Info.Length;
            slot.LaneVolume = name;
            volume.ReadingFor.Add(waiting.Info.TargetId);
            _state.Running.Add(id);
            lanes.Add(new LaneSpec(id, waiting.Info.TargetId, slot.Root, waiting.Info.DestinationPath, memory.CapOf(slot.Config, chunk)));
            turn.Publish(new TransferStarted(waiting.Info));
        }
        volume.Reading = true;
        turn.Run(new ReadShared(name, entry.Path, entry.Length, lanes, new ReadMemory(memory.Mode, memory.LimitRam, memory.KeepFreeRam)));
    }

    private void Start(Waiting waiting, TargetSlot slot, Turn turn)
    {
        _state.Running.Add(waiting.Info.Id);
        slot.Busy = true;
        turn.Publish(new TransferStarted(waiting.Info));
        turn.Run(new WriteFile(waiting.Info.Id, waiting.Info.TargetId, slot.Root, waiting.Info.SourcePath, waiting.Info.DestinationPath));
    }
}
