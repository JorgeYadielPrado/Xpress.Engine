using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Inventory;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.WorkList;

/// <summary>
/// La lista de trabajo de cada destino: lo que espera, lo que se copia, lo que ya
/// está y lo fallido, en el orden en que se encoló. Cancelar saca el fichero de la lista. Es dueña del
/// orden que ve el usuario; el reparto se entera de «copiar primero» por <see cref="MovedFirst"/>.
/// </summary>
internal sealed class WorkListFeature(TargetRegistry targets)
{
    private readonly Dictionary<TargetId, TargetRows> _targets = [];
    private long _firstOrder;

    public void Register(Routes routes)
    {
        routes.Fact<TransfersQueued>(OnQueued);
        routes.Fact<TransferStarted>((f, _) => Set(f.Transfer, WorkState.Copying));
        routes.Fact<TransferRequeued>((f, _) =>
        {
            if (f.From == 0)
            {
                Set(f.Transfer, WorkState.Queued);   // si no, está a medias
            }
        });
        routes.Fact<AttemptFailed>((f, _) => Set(f.Transfer, WorkState.Queued));   // espera su reintento
        routes.Fact<TransferResized>((f, _) =>
        {
            if (_targets.TryGetValue(f.Transfer.TargetId, out var work) && work.ById.TryGetValue(f.Transfer.Id, out var node))
            {
                node.Value.Length = f.Transfer.Length;
            }
        });
        routes.Fact<TransferEnded>(OnEnded);
        routes.Fact<SessionRenewed>((f, _) => _targets.Remove(f.Target));   // sin trabajo abierto: solo quedaba lo entregado
        routes.Request<GetWork, IReadOnlyList<WorkItem>>((r, _) =>
            _targets.TryGetValue(r.Target, out var work) ? [.. work.Rows.Select(row => row.ToItem())] : []);
        routes.Request<GetFolderWork, FolderWork>((r, _) => _targets.TryGetValue(r.Target, out var work) ? work.In(r.Folder) : new FolderWork([], []));
        routes.Request<CountWork, int>((r, _) => _targets.TryGetValue(r.Target, out var work) ? work.Rows.Count : 0);
        routes.Request<CopyFirst, bool>(OnCopyFirst);
        routes.Request<MoveInWork, bool>(OnMove);
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, work) in _targets)
            {
                if (work.IsReordered)
                {
                    f.Draft.Of(id).Order = [.. work.Rows.Select(r => r.Relative)];
                }
            }
        });
        routes.Request<RemoveFromWork, int>(OnRemove);
        routes.Fact<DeliveredChanged>((f, _) =>
        {
            if (!_targets.TryGetValue(f.Target, out var work))
            {
                return;
            }

            foreach (var file in f.Gone)
            {
                Gone(work, file.Path);
            }

            foreach (var move in f.Moved.Where(m => Gone(work, m.From)).ToList())
            {
                Arrive(work, move.To, move.Length);
            }
        });
        routes.Fact<NoRoomDropped>((f, _) =>
        {
            if (!_targets.TryGetValue(f.Target, out var work))
            {
                return;
            }

            foreach (var id in f.Ids)
            {
                if (work.ById.TryGetValue(id, out var node))
                {
                    work.Remove(node);
                }
            }
        });
    }

    private void OnQueued(TransfersQueued fact, Turn turn)
    {
        foreach (var queued in fact.Transfers)
        {
            var info = queued.Transfer;
            var work = Of(info.TargetId);
            var row = new WorkRow(info.Id, queued.Relative, info.Length, info.SourcePath);
            LinkedListNode<WorkRow> node;
            if (work.ByPath.TryGetValue(queued.Relative, out var latest))
            {
                if (latest.Value.State is WorkState.Failed or WorkState.NoRoom)
                {
                    // Un fallo (o algo que no cabía) que vuelve a copiarse sale solo como lo que es ahora, en su sitio.
                    node = work.Rows.AddAfter(latest, row);
                    work.Remove(latest);
                }
                else
                {
                    // Lo ya entregado de esa ruta sale justo antes de su copia nueva, hasta que esta termine.
                    node = work.Rows.AddAfter(latest, row);
                    row.Replaces = latest.Value.State == WorkState.Done ? latest : latest.Value.Replaces;
                }
            }
            else
            {
                node = work.Rows.AddLast(row);
            }
            work.ById[info.Id] = node;
            work.ByPath[queued.Relative] = node;
        }
    }

    private void Set(TransferInfo info, WorkState state)
    {
        if (_targets.TryGetValue(info.TargetId, out var work) && work.ById.TryGetValue(info.Id, out var node))
        {
            node.Value.State = state;
        }
    }

    private void OnEnded(TransferEnded fact, Turn turn)
    {
        var work = Of(fact.Transfer.TargetId);
        var arrived = fact.IsOnTarget;
        if (!work.ById.TryGetValue(fact.Transfer.Id, out var node))
        {
            // Lo que ya estaba al planificar no llegó a la cola: entra en la lista como lo que hay.
            if (arrived)
            {
                Arrive(work, fact.Relative, fact.Transfer.Length);
            }
            else if (fact.Ending == Ending.NoRoom)
            {
                Outside(work, fact, WorkState.NoRoom);
            }
            else if (fact.Ending == Ending.Failed)
            {
                Outside(work, fact, WorkState.Failed);   // de una sesión guardada
            }

            return;
        }
        var row = node.Value;
        switch (fact.Ending)
        {
            case Ending.Failed:
                row.State = WorkState.Failed;
                (row.Code, row.Detail) = (fact.Code, fact.Detail);
                break;
            case var _ when arrived:
                work.ById.Remove(row.Id);
                row.State = WorkState.Done;
                row.First = false;
                if (row.Replaces is { List: not null } before)
                {
                    work.Rows.Remove(before);
                }

                row.Replaces = null;
                break;
            default:
                // Cancelado u omitido: sale de la lista (los contadores de la tirada sí lo cuentan).
                work.Remove(node);
                break;
        }
    }

    /// <summary>No está en cola pero sale en la lista (no cabe, o ya venía fallido): una vez por ruta, manda lo último.</summary>
    private static void Outside(TargetRows work, TransferEnded fact, WorkState state)
    {
        var row = new WorkRow(fact.Transfer.Id, fact.Relative, fact.Transfer.Length, fact.Transfer.SourcePath) { State = state, Code = fact.Code, Detail = fact.Detail };
        LinkedListNode<WorkRow> node;
        if (work.ByPath.TryGetValue(fact.Relative, out var latest))
        {
            node = work.Rows.AddAfter(latest, row);
            if (latest.Value.State is WorkState.NoRoom or WorkState.Failed)
            {
                work.Remove(latest);
            }
            else
            {
                row.Replaces = latest.Value.State == WorkState.Done ? latest : latest.Value.Replaces;
            }
        }
        else
        {
            node = work.Rows.AddLast(row);
        }

        work.ById[row.Id] = node;
        work.ByPath[fact.Relative] = node;
    }

    /// <summary>Lo entregado en esa ruta ya no está en el destino. Contesta si salía en la lista.</summary>
    private static bool Gone(TargetRows work, string relative)
    {
        if (!work.ByPath.TryGetValue(relative, out var node))
        {
            return false;
        }

        if (node.Value.State != WorkState.Done)
        {
            node = node.Value.Replaces;   // vuelve a copiarse: solo sale lo que había
        }

        if (node is not { List: not null })
        {
            return false;
        }

        work.Remove(node);
        return true;
    }

    private static void Arrive(TargetRows work, string relative, long length)
    {
        if (work.ByPath.TryGetValue(relative, out var latest))
        {
            if (latest.Value.State == WorkState.NoRoom)
            {
                work.Remove(latest);   // esperaba sitio, pero ya está
                work.ByPath.TryGetValue(relative, out latest);
            }
            if (latest?.Value.State == WorkState.Done)
            {
                latest.Value.Length = length;
                return;
            }
        }
        var row = new WorkRow(default, relative, length, null) { State = WorkState.Done };
        work.ByPath[relative] = work.Rows.AddLast(row);
    }

    private bool OnCopyFirst(CopyFirst request, Turn turn)
    {
        if (!_targets.TryGetValue(request.Target, out var work) || !work.ById.TryGetValue(request.Id, out var node)
            || node.Value.State != WorkState.Queued)
        {
            return false;
        }
        // Delante del primero que espera sin haberse pedido primero: detrás de lo movido antes.
        var before = work.Rows.First;
        while (before is not null && (before == node || before.Value.State != WorkState.Queued || before.Value.First))
        {
            before = before.Next;
        }

        if (before is not null)
        {
            work.Rows.Remove(node);
            work.Rows.AddBefore(before, node);
        }
        node.Value.First = work.IsReordered = true;
        turn.Publish(new MovedFirst(request.Id, ++_firstOrder));
        return true;
    }

    private bool OnMove(MoveInWork request, Turn turn)
    {
        if (targets.Find(request.Target) is not { Config.Read: ReadMode.Isolated } || !_targets.TryGetValue(request.Target, out var work))
        {
            return false;
        }

        LinkedListNode<WorkRow>? InLine(TransferId id) => work.ById.TryGetValue(id, out var node) && node.Value.State == WorkState.Queued ? node : null;
        var moved = request.Ids.Distinct().Select(InLine).OfType<LinkedListNode<WorkRow>>().ToList();
        LinkedListNode<WorkRow>? before = null;
        if (request.Before is { } id)
        {
            before = InLine(id);
            if (before is null)
            {
                return false;   // ya empezó: ahí no se puede poner nada delante
            }

            while (before is not null && moved.Contains(before))
            {
                before = before.Next;
            }
        }
        if (moved.Count == 0)
        {
            return false;
        }

        foreach (var node in moved)
        {
            work.Rows.Remove(node);
            if (before is null)
            {
                work.Rows.AddLast(node);
            }
            else
            {
                work.Rows.AddBefore(before, node);
            }

            node.Value.First = false;
        }
        work.IsReordered = true;
        turn.Publish(new WorkReordered(request.Target, [.. work.Rows.Where(r => r.State == WorkState.Queued).Select(r => r.Id)]));
        return true;
    }

    private int OnRemove(RemoveFromWork request, Turn turn)
    {
        if (!_targets.TryGetValue(request.Target, out var work))
        {
            return 0;
        }

        var removed = 0;
        List<TransferId> gone = [];
        foreach (var id in request.Ids.Distinct())
        {
            if (id == default || !work.ById.TryGetValue(id, out var node))
            {
                continue;
            }

            gone.Add(id);
            work.Remove(node);
            removed++;
        }
        if (gone.Count > 0)
        {
            turn.Publish(new WorkRemoved(gone));
        }

        return removed;
    }

    private TargetRows Of(TargetId target)
    {
        if (!_targets.TryGetValue(target, out var work))
        {
            _targets[target] = work = new TargetRows();
        }

        return work;
    }
}
