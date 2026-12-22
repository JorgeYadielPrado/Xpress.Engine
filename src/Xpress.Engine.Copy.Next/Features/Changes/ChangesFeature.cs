using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Changes;

/// <summary>
/// Que otro toque un destino mientras se copia (plan F10): da permiso solo si nada va hacia esas rutas, y mientras
/// dura ese destino no empieza ficheros (lo dice la pausa). No sabe quién es ni qué hace: un explorador, la app…
/// </summary>
internal sealed class ChangesFeature
{
    private sealed class Device
    {
        public bool Online { get; set; }

        /// <summary>Hacia dónde va algo en cola o copiándose.</summary>
        public Dictionary<TransferId, string> Open { get; } = [];
        public List<ChangeTicket> InLine { get; } = [];
    }

    private readonly Dictionary<TargetId, Device> _devices = [];
    private readonly HashSet<ChangeTicket> _active = [];

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, _) => _devices[f.Id] = new Device { Online = f.Online });
        routes.Fact<TargetRetired>((f, _) => _devices.Remove(f.Id));
        routes.Fact<TargetWentOffline>((f, turn) => On(f.Target, d =>
        {
            d.Online = false;
            TryAgain(d, turn);   // quien esperaba se entera de que no está
        }));
        routes.Fact<TargetCameBack>((f, _) => On(f.Target, d => d.Online = true));
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) On(queued.Transfer.TargetId, d => d.Open[queued.Transfer.Id] = queued.Relative);
        });
        routes.Fact<TransferEnded>((f, turn) => On(f.Transfer.TargetId, d =>
        {
            if (d.Open.Remove(f.Transfer.Id)) TryAgain(d, turn);
        }));
        routes.Command<StartChange>((c, turn) => Start(c.Ticket, turn));
        routes.Command<EndChange>((c, turn) =>
        {
            if (_active.Remove(c.Ticket)) turn.Publish(new ChangeEnded(c.Ticket.Target, c.Ticket.Items));
            else On(c.Ticket.Target, d => d.InLine.Remove(c.Ticket));   // lo dejó antes de que le tocara
        });
    }

    private void On(TargetId id, Action<Device> change)
    {
        if (_devices.TryGetValue(id, out var device)) change(device);
    }

    private void Start(ChangeTicket ticket, Turn turn)
    {
        if (!_devices.TryGetValue(ticket.Target, out var device)) ticket.Reply(new ChangeRefusal(TextKey.UnknownTarget));
        else if (!device.Online) ticket.Reply(new ChangeRefusal(TextKey.TargetNotConnected));
        else if (ChangeRules.BusyAt(ticket.Items, device.Open.Values) is { } busy)
        {
            if (ticket.WaitForOpen) device.InLine.Add(ticket);
            else ticket.Reply(new ChangeRefusal(TextKey.BeingCopied, busy));
        }
        else
        {
            _active.Add(ticket);
            turn.Publish(new ChangeStarted(ticket.Target, ticket.Items));
            ticket.Reply(null);
        }
    }

    private void TryAgain(Device device, Turn turn)
    {
        if (device.InLine.Count == 0) return;
        List<ChangeTicket> waiting = [.. device.InLine];
        device.InLine.Clear();
        foreach (var ticket in waiting) Start(ticket, turn);
    }
}
