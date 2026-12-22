using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Memory;
using Xpress.Engine.Copy.Next.Features.Pause;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;
using Xpress.Engine.Copy.Next.Features.WorkList;

namespace Xpress.Engine.Copy.Next.Features.Dispatch;

/// <summary>
/// Decide qué se copia ahora y cómo (plan §3.3, «Pipeline»). Lleva qué espera y qué se copia; cuando algo cambia,
/// da su turno a cada destino que copia por su cuenta (<see cref="TargetTurns"/>) y a cada lector compartido
/// (<see cref="ReaderTurns"/>).
/// </summary>
internal sealed class DispatchFeature
{
    private readonly DispatchState _state;
    private readonly TargetTurns _targets;
    private readonly ReaderTurns _readers;

    public DispatchFeature(MemoryProfile memory, int chunk)
    {
        _state = new DispatchState(memory);
        _targets = new TargetTurns(_state);
        _readers = new ReaderTurns(_state, chunk);
    }

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _state.Targets[f.Id] = new TargetSlot(f.Root, f.Config));
        routes.Fact<TransfersQueued>(OnQueued);
        routes.Fact<TransferEnded>(OnEnded);
        routes.Command<SharedReadDone>((c, turn) =>
        {
            _readers.Done(c.Read);
            Dispatch(turn);
        });
        routes.Fact<FreeRamChanged>((f, _) => _state.FreeRam = f.Bytes);
        routes.Fact<TargetGatesChanged>((f, turn) =>
        {
            var opened = false;
            foreach (var gate in f.Gates)
            {
                if (!_state.Targets.TryGetValue(gate.Target, out var slot)) continue;
                slot.CanStart = gate.CanStart;
                opened |= gate.CanStart;
            }
            if (opened) Dispatch(turn);
        });
        routes.Fact<TransferRequeued>(OnRequeued);
        routes.Fact<TargetCameBack>((f, _) =>
        {
            // Volvió en otra raíz: lo suyo en espera se escribe en la nueva.
            if (!_state.Targets.TryGetValue(f.Target, out var slot) || Paths.Comparer.Equals(f.OldRoot, f.NewRoot)) return;
            slot.Root = f.NewRoot;
            foreach (var (id, waiting) in _state.Transfers.Where(t => t.Value.Info.TargetId == f.Target).ToList())
                _state.Transfers[id] = waiting with { Info = waiting.Info with { DestinationPath = Paths.Rebase(f.OldRoot, f.NewRoot, waiting.Info.DestinationPath) } };
        });
        routes.Fact<AttemptFailed>((f, turn) =>
        {
            // Falló y espera su reintento fuera de toda cola: suelta lo que ocupaba.
            if (_state.Transfers.TryGetValue(f.Transfer.Id, out var waiting) && Stop(waiting)) Dispatch(turn);
        });
        routes.Fact<MovedFirst>(OnMovedFirst);
        routes.Fact<TargetPriorityChanged>((f, turn) =>
        {
            if (!_state.Targets.TryGetValue(f.Target, out var slot)) return;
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
        _readers.Run(turn);
    }

    private void OnQueued(TransfersQueued fact, Turn turn)
    {
        foreach (var queued in fact.Transfers)
        {
            var info = queued.Transfer;
            var config = _state.Targets[info.TargetId].Config;
            var route = config.Read == ReadMode.Isolated ? Route.Isolated
                : config.CopiesDirect(info.Length) ? Route.Direct : Route.Shared;
            _state.Enqueue(_state.Transfers[info.Id] = new Waiting(info, route, queued.Volume));
        }
        Dispatch(turn);
    }

    /// <summary>
    /// Copiar primero: pasa delante de lo suyo (detrás de lo pedido antes). En un volumen es el fichero el que pasa
    /// delante, y los demás destinos que lo esperan lo reciben a la vez.
    /// </summary>
    private void OnMovedFirst(MovedFirst fact, Turn turn)
    {
        if (!_state.Transfers.TryGetValue(fact.Id, out var waiting) || _state.Running.Contains(fact.Id)) return;
        _state.MoveFirst(waiting, fact.Order);
        Dispatch(turn);
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var id = fact.Transfer.Id;
        if (_state.Transfers.Remove(id, out var waiting))
        {
            _state.Dequeue(waiting);   // si terminó sin empezar (cancelada o al cerrar)
            if (Stop(waiting)) Dispatch(turn);
        }
        _state.Firsts.Remove(id);
    }

    /// <summary>
    /// Cortada por una pausa, o lista para su reintento: deja libre lo que ocupaba (si aún lo ocupaba) y
    /// vuelve a esperar en su sitio del orden de llegada. No empezará hasta que su destino pueda.
    /// </summary>
    private void OnRequeued(TransferRequeued fact, Turn turn)
    {
        if (!_state.Transfers.TryGetValue(fact.Transfer.Id, out var waiting)) return;
        Stop(waiting);
        _state.Dequeue(waiting);
        // Un reintento vuelve con el tamaño que tiene ahora su origen.
        _state.Enqueue(_state.Transfers[fact.Transfer.Id] = waiting with { Info = fact.Transfer });
        Dispatch(turn);
    }

    /// <summary>Deja de copiarse y suelta lo que ocupaba: su carril o su turno. Contesta si se copiaba.</summary>
    private bool Stop(Waiting waiting)
    {
        if (!_state.Running.Remove(waiting.Info.Id)) return false;
        var slot = _state.Targets[waiting.Info.TargetId];
        if (waiting.Route == Route.Shared) _readers.LaneClosed(waiting.Info, slot);
        else slot.Busy = false;
        return true;
    }
}
