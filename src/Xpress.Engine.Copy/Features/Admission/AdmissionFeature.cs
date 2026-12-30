using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.AlreadyThere;
using Xpress.Engine.Copy.Features.NoRoom;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Sync;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Admission;

/// <summary>
/// La puerta por la que entra todo lo planificado, de uno en uno y en orden: cada lote decide con todo lo anterior ya
/// contado. Solo lleva el turno; qué hacer en cada paso lo dice su dueño: <b>Sync</b> borra y mueve, <b>NoRoom</b>
/// mide y corta lo que no cabe, <b>AlreadyThere</b> quita lo que ya está.
/// </summary>
internal sealed class AdmissionFeature
{
    private readonly Queue<HeldPlan> _held = [];
    private long _lastTicket;

    public void Register(Routes routes)
    {
        routes.Fact<FilesPlanned>((plan, turn) =>
        {
            var held = new HeldPlan(++_lastTicket, plan);
            _held.Enqueue(held);
            if (!held.NeedsSync)
            {
                AskRoom(held, turn);   // se adelanta; si no, se mide después de borrar
            }

            Next(turn);
        });
        routes.Fact<PlanSynced>((f, turn) =>
        {
            if (Current(AdmissionStep.Syncing, f.Scan) is not { } held)
            {
                return;
            }

            held.Plan = held.Plan with { Files = f.Files };
            held.NeedsSync = false;
            held.Step = AdmissionStep.Pending;
            AskRoom(held, turn);
        });
        routes.Fact<RoomKnown>((f, turn) =>
        {
            if (_held.FirstOrDefault(h => h.Ticket == f.Ticket) is { } held)
            {
                held.RoomKnown = true;
            }

            Next(turn);
        });
        // Desde aquí, todo en el mismo turno: nada puede cambiar entre lo que se decide y lo que entra.
        routes.Fact<PlanSifted>((f, turn) =>
        {
            if (Current(AdmissionStep.Entering, f.Scan) is { } held)
            {
                turn.Publish(new CutDue(held.Wanted(f.Files)));
            }
        });
        routes.Fact<PlanCut>((f, turn) => turn.Publish(new FilesAdmitted(f.Plan.Job, f.Plan.Files, f.Plan.Scan, f.Plan.Last)));
        routes.Fact<TargetCancelled>((f, _) =>
        {
            foreach (var held in _held)
            {
                held.Cancelled.Add(f.Target);
            }
        });
        routes.Fact<FilesTaken>((_, turn) =>
        {
            _held.Dequeue();
            Next(turn);
        });
    }

    private HeldPlan? Current(AdmissionStep step, long scan) =>
        _held.TryPeek(out var held) && held.Step == step && held.Plan.Scan == scan ? held : null;

    private static void AskRoom(HeldPlan held, Turn turn) =>
        turn.Publish(new RoomWanted(held.Ticket, [.. held.Plan.Files.Where(f => f.Skip is null).Select(f => f.Target).Distinct()]));

    private void Next(Turn turn)
    {
        if (!_held.TryPeek(out var held) || held.Step != AdmissionStep.Pending)
        {
            return;
        }

        if (held.NeedsSync)
        {
            held.Step = AdmissionStep.Syncing;   // le toca: todo lo de antes ya está contado, y lo de después espera
            turn.Publish(new SyncDue(held.Wanted()));
        }
        else if (held.RoomKnown)
        {
            held.Step = AdmissionStep.Entering;
            turn.Publish(new SiftDue(held.Wanted()));
        }
    }
}
