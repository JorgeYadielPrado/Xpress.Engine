using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Changes;

/// <summary>
/// Que otro toque un destino mientras se copia: da permiso solo si nada va hacia esas rutas, y mientras
/// dura no se escribe en ese destino (lo dice la pausa): lo que iba a medias espera y sigue después donde estaba. No sabe quién es ni qué hace: un explorador, la app…
/// </summary>
internal sealed class ChangesFeature(TargetRegistry targets)
{
    // Quien espera a que termine lo que va hacia sus rutas.
    private readonly List<ChangeTicket> _inLine = [];
    private readonly HashSet<ChangeTicket> _active = [];

    public void Register(Routes routes)
    {
        routes.Fact<TargetWentOffline>((f, turn) => TryAgain(f.Target, turn));   // quien esperaba se entera de que no está
        routes.Fact<TransferEnded>((f, turn) => TryAgain(f.Transfer.TargetId, turn));
        routes.Fact<ChangeUnderway>((f, turn) => turn.Run(new WhenQuiet([f.Ticket.Target], () => f.Ticket.Reply(null))));
        routes.Command<StartChange>((c, turn) => Start(c.Ticket, turn));
        routes.Command<EndChange>((c, turn) =>
        {
            if (_active.Remove(c.Ticket))
            {
                targets.TouchedOf(c.Ticket.Target)?.End(c.Ticket.Items);
                turn.Publish(new ChangeEnded(c.Ticket.Target, c.Ticket.Items));
            }
            else
            {
                _inLine.Remove(c.Ticket);   // lo dejó antes de que le tocara
            }
        });
    }

    private void Start(ChangeTicket ticket, Turn turn)
    {
        if (targets.RootOf(ticket.Target) is null)
        {
            ticket.Reply(new ChangeRefusal(TextKey.UnknownTarget));
        }
        else if (!targets.IsConnected(ticket.Target))
        {
            ticket.Reply(new ChangeRefusal(TextKey.TargetNotConnected));
        }
        else if (ChangeRules.BusyAt(ticket.Items, targets.GoingTo(ticket.Target)) is { } busy)
        {
            if (ticket.WaitForOpen)
            {
                _inLine.Add(ticket);
            }
            else
            {
                ticket.Reply(new ChangeRefusal(TextKey.BeingCopied, busy));
            }
        }
        else
        {
            _active.Add(ticket);
            targets.TouchedOf(ticket.Target)?.Begin(ticket.Items);
            turn.Publish(new ChangeStarted(ticket.Target, ticket.Items));
            turn.Publish(new ChangeUnderway(ticket));   // detrás: para entonces ya se mandó parar
        }
    }

    private void TryAgain(TargetId target, Turn turn)
    {
        if (_inLine.Count == 0)
        {
            return;
        }

        List<ChangeTicket> waiting = [.. _inLine.Where(t => t.Target == target)];
        _inLine.RemoveAll(waiting.Contains);
        foreach (var ticket in waiting)
        {
            Start(ticket, turn);
        }
    }
}
