using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Failures;
using Xpress.Engine.Copy.Features.Memory;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Features.Watchdog;
using Xpress.Engine.Copy.Features.WorkList;

namespace Xpress.Engine.Copy.Features.Dispatch;

/// <summary>
/// Decide qué se copia ahora y cómo. Lleva qué espera y qué se copia; cuando algo cambia,
/// da su turno a cada destino que copia por su cuenta (<see cref="TargetTurns"/>) y a cada lector compartido
/// (<see cref="ReaderTurns"/>), y hace soltar a los parados que estorban (<see cref="HeldTargets"/>).
/// </summary>
internal sealed class DispatchFeature
{
    private readonly ITargetPlaces _places;
    private readonly IDevices _devices;
    private readonly DispatchState _state;
    private readonly TargetTurns _targets;
    private readonly ReaderTurns _readers;
    private readonly HeldTargets _held;

    public DispatchFeature(ITargetPlaces places, IDevices devices, MemoryProfile memory, int chunk)
    {
        _places = places;
        _devices = devices;
        _state = new DispatchState(places, memory);
        _targets = new TargetTurns(_state);
        _readers = new ReaderTurns(_state, chunk);
        _held = new HeldTargets(_state, _readers);
    }

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _state.Targets[f.Id] = new TargetSlot(f.Config, () => _state.CanStart(f.Id)));
        routes.Fact<TransfersQueued>(OnQueued);
        routes.Fact<TransferEnded>(OnEnded);
        routes.Command<SharedReadDone>(OnReadDone);
        routes.Command<LaneWrote>(OnWrote);
        routes.Command<InTheWay>((c, turn) => _held.Awaits(c.Target, turn));
        routes.Command<MakeWayDue>((c, turn) => _held.LetGo(c, turn));
        routes.Fact<TransferWithdrawn>((f, _) =>
        {
            if (_state.Transfers.TryGetValue(f.Id, out var waiting))
            {
                _state.Dequeue(waiting);
            }
        });
        routes.Fact<ReaderChanged>(OnReaderChanged);
        routes.Fact<SourceAway>((f, turn) =>
        {
            _state.Reader(f.Volume).Away = f.IsAway;
            if (!f.IsAway)
            {
                Dispatch(turn);
            }
        });
        routes.Fact<SourceSwitched>(OnSwitched);
        routes.Fact<HelperHas>(OnHelperHas);
        routes.Fact<PhotoTaken>(OnPhoto);
        routes.Fact<FreeRamChanged>((f, _) => _state.FreeRam = f.Bytes);
        routes.Command<BriefDue>(OnBriefDue);
        routes.Fact<TargetGatesChanged>(OnGates);
        routes.Fact<TransferRequeued>(OnRequeued);
        routes.Fact<TakingStock>((f, _) => new WaitReasons(_state).Tell(f.Stock));
        routes.Fact<StuckFound>(OnStuck);
        routes.Fact<TransferResized>(OnResized);
        routes.Fact<TargetCameBack>(OnCameBack);
        routes.Fact<AttemptFailed>((f, turn) =>
        {
            // Falló y espera su reintento fuera de toda cola: suelta lo que ocupaba.
            if (_state.Transfers.TryGetValue(f.Transfer.Id, out var waiting) && Stop(waiting))
            {
                Dispatch(turn);
            }
        });
        routes.Fact<MovedFirst>(OnMovedFirst);
        routes.Fact<WorkReordered>((f, _) =>
        {
            if (_state.Targets.TryGetValue(f.Target, out var slot))
            {
                slot.Own.Reorder([.. f.Order.Where(_state.Transfers.ContainsKey).Select(id => (_state.Transfers[id].Volume, id))]);
            }
        });
        routes.Fact<TargetPriorityChanged>((f, turn) =>
        {
            if (!_state.Targets.TryGetValue(f.Target, out var slot))
            {
                return;
            }

            slot.Priority = f.Priority;
            Dispatch(turn);
        });
        routes.Fact<MemoryChanged>((f, turn) =>
        {
            _state.Memory = f.Profile;
            Dispatch(turn);
        });
    }

    private void Dispatch(Turn turn)
    {
        _targets.Run(turn);
        Read(turn);
    }

    private void Read(Turn turn)
    {
        _readers.Run(turn);
        _held.AskAll(turn);
    }

    private void OnReadDone(SharedReadDone command, Turn turn)
    {
        if (_readers.Done(command.Read, command.Failed, turn) is { Helped: true } read)
        {
            turn.Publish(new HelpedReadDone(read.Volume, read.Disk, Worked: !command.Failed));
        }

        Dispatch(turn);
    }

    private void OnWrote(LaneWrote command, Turn turn)
    {
        if (!_state.Transfers.TryGetValue(command.Id, out var waiting))
        {
            return;
        }

        _readers.Wrote(command.Id, _state.Targets[waiting.Info.TargetId], command.Bytes);
        if (_state.Volumes.Count > 0)
        {
            Read(turn);   // hay algo esperando a que hubiera sitio
        }
    }

    private void OnSwitched(SourceSwitched fact, Turn turn)
    {
        // Aún no se lee del nuevo: detrás viene cómo hay que leerlo (ReaderChanged), que puede ser en pausa.
        foreach (var switched in fact.Open)
        {
            if (!_state.Transfers.TryGetValue(switched.Transfer.Id, out var before))
            {
                continue;
            }

            var waited = _state.Dequeue(before);
            var now = _state.Put(before with { Info = before.Info with { SourcePath = switched.Transfer.SourcePath }, Volume = fact.To, LastWriteUtc = switched.LastWriteUtc, From = 0 });
            if (waited)
            {
                _state.Enqueue(now);
            }
        }
    }

    private void OnHelperHas(HelperHas fact, Turn turn)
    {
        if (!_state.Reader(fact.Volume).Helpers.TryGetValue(fact.Disk, out var has))
        {
            return;
        }

        foreach (var (path, file) in fact.Files)
        {
            has[path] = file;
        }

        Dispatch(turn);
    }

    private void OnPhoto(PhotoTaken fact, Turn turn)
    {
        foreach (var (volume, load) in _state.Load)
        {
            (fact.Draft.Reader(volume).Files, fact.Draft.Reader(volume).Bytes) = load;
        }

        foreach (var (volume, queue) in _state.Volumes)
        {
            (fact.Draft.Reader(volume).Queued, fact.Draft.Reader(volume).CanServe) = ((queue.Files, queue.Bytes), queue.Any(id => _state.Targets[id].CanStart || _state.IsTouched(id)));   // que alguien lo toque es cosa interna: no se ve
        }

        foreach (var (id, slot) in _state.Targets)
        {
            var photo = fact.Draft.Of(id);
            (photo.Priority, photo.Read) = (slot.Priority, slot.Config.Read ?? ReadMode.Shared);
            photo.Ram = photo.Ram with { Limit = slot.Config.Read == ReadMode.Isolated ? slot.Config.Isolated.MaxRam : _readers.CapOf(slot) };
        }
    }

    private void OnBriefDue(BriefDue command, Turn turn)
    {
        foreach (var id in command.Targets)
        {
            if (_state.Targets.TryGetValue(id, out var slot))
            {
                slot.IsBrief = false;
            }
        }

        Dispatch(turn);
    }

    private void OnGates(TargetGatesChanged fact, Turn turn)
    {
        // Quien para un momento vuelve enseguida: leer sin él sería leer el fichero otra vez para él.
        var brief = new List<TargetId>();
        foreach (var gate in fact.Gates)
        {
            if (!_state.Targets.TryGetValue(gate.Target, out var slot))
            {
                continue;
            }

            slot.IsBrief = _places.IsBrieflyStopped(gate.Target);
            if (slot.IsBrief)
            {
                brief.Add(gate.Target);
            }
        }
        if (brief.Count > 0)
        {
            turn.After(HeldTargets.Grace, new BriefDue(brief));
        }

        if (fact.Gates.Any(g => g.CanStart))
        {
            Dispatch(turn);
        }
    }

    private void OnStuck(StuckFound fact, Turn turn)
    {
        // El lector que los leía se perdió con ellos: su disco queda libre para leer otra vez.
        if (!fact.Lost)
        {
            return;
        }

        foreach (var read in fact.Transfers.Select(id => _state.LaneReads.GetValueOrDefault(id)).OfType<ActiveRead>().Distinct().ToList())
        {
            _readers.Done(read.Id, failed: true, turn);
        }
    }

    private void OnResized(TransferResized fact, Turn turn)
    {
        if (!_state.Transfers.TryGetValue(fact.Transfer.Id, out var before))
        {
            return;
        }

        _state.Put(before with { Info = fact.Transfer });
        _readers.Resized(fact, _state.Targets[fact.Transfer.TargetId]);
    }

    private void OnCameBack(TargetCameBack fact, Turn turn)
    {
        // Volvió en otra raíz: lo suyo en espera se escribe en la nueva.
        if (Paths.Comparer.Equals(fact.OldRoot, fact.NewRoot))
        {
            return;
        }

        foreach (var waiting in _state.Transfers.Values.Where(t => t.Info.TargetId == fact.Target).ToList())
        {
            _state.Put(waiting with { Info = waiting.Info with { DestinationPath = DevicePath.Moved(fact.OldRoot, fact.NewRoot, waiting.Info.DestinationPath) } });
        }
    }

    private void OnReaderChanged(ReaderChanged fact, Turn turn)
    {
        var reader = _state.Reader(fact.Volume);
        (reader.Paused, reader.Parallel) = (fact.Paused, fact.Parallel);
        foreach (var gone in reader.Helpers.Keys.Except(fact.Helpers, Paths.Comparer).ToList())
        {
            reader.Helpers.Remove(gone);
        }

        foreach (var disk in fact.Helpers)
        {
            reader.Helpers.TryAdd(disk, new(Paths.Comparer));
        }

        Dispatch(turn);
    }

    private void OnQueued(TransfersQueued fact, Turn turn)
    {
        foreach (var queued in fact.Transfers)
        {
            var info = queued.Transfer;
            var config = _state.Targets[info.TargetId].Config;
            // De un celular se lee una sola vez para todos, también para quien copia por su cuenta: solo hace una cosa a la vez, y es lento.
            var route = DevicePath.IsAddress(queued.Volume) ? Route.Shared
                : config.Read == ReadMode.Isolated ? Route.Isolated
                : config.CopiesDirect(info.Length) ? Route.Direct : Route.Shared;
            _state.Enqueue(_state.Put(new Waiting(info, route, queued.Volume, queued.LastWriteUtc)));
        }
        Dispatch(turn);
    }

    /// <summary>
    /// Copiar primero: pasa delante de lo suyo (detrás de lo pedido antes). En un volumen es el fichero el que pasa
    /// delante, y los demás destinos que lo esperan lo reciben a la vez.
    /// </summary>
    private void OnMovedFirst(MovedFirst fact, Turn turn)
    {
        if (!_state.Transfers.TryGetValue(fact.Id, out var waiting) || _state.Running.Contains(fact.Id))
        {
            return;
        }

        _state.MoveFirst(waiting, fact.Order);
        Dispatch(turn);
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var id = fact.Transfer.Id;
        if (_state.Drop(id) is { } waiting)
        {
            _state.Dequeue(waiting);   // si terminó sin empezar (cancelada o al cerrar)
            if (Stop(waiting))
            {
                Dispatch(turn);
            }
        }
        _state.Firsts.Remove(id);
        if (_state.Targets.TryGetValue(fact.Transfer.TargetId, out var slot))
        {
            slot.Own.Forget(id);
        }
    }

    /// <summary>
    /// Cortada por una pausa, o lista para su reintento: deja libre lo que ocupaba (si aún lo ocupaba) y
    /// vuelve a esperar en su sitio del orden de llegada. No empezará hasta que su destino pueda.
    /// </summary>
    private void OnRequeued(TransferRequeued fact, Turn turn)
    {
        if (!_state.Transfers.TryGetValue(fact.Transfer.Id, out var waiting))
        {
            return;
        }

        Stop(waiting);
        _state.Dequeue(waiting);
        _state.Enqueue(_state.Put(waiting with { Info = fact.Transfer, From = _devices.At(waiting.Volume).Can.ReadsFromAnyByte ? fact.From : 0 }));
        Dispatch(turn);
    }

    /// <summary>Deja de copiarse y suelta lo que ocupaba: su carril o su turno. Contesta si se copiaba.</summary>
    private bool Stop(Waiting waiting)
    {
        if (!_state.Running.Remove(waiting.Info.Id))
        {
            return false;
        }

        var slot = _state.Targets[waiting.Info.TargetId];
        if (waiting.Route == Route.Shared)
        {
            _readers.LaneClosed(waiting.Info, slot);
        }
        else
        {
            slot.Busy = false;
        }

        return true;
    }
}
