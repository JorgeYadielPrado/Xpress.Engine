using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Progress;
using Xpress.Engine.Copy.Next.Features.Targets;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Connection;

/// <summary>
/// Si cada destino está (plan §3.3, «Connection»). Una sola sonda por destino, nunca una por fichero:
/// la vuelta periódica (<see cref="EngineTimings.TargetWatchEvery"/>) mira si siguen ahí y si volvieron
/// los desconectados; tras un error, una vigilancia corta (<see cref="EngineTimings.DeviceProbeWindow"/>)
/// dice si fue una desconexión. Desconectado, el destino para (como una pausa) y sus ficheros esperan sin
/// gastar intentos; vuelve solo con certeza (<see cref="ConnectionRules"/>). También deja la marca de
/// sesión antes del primer fichero.
/// </summary>
internal sealed class ConnectionFeature(EngineTimings timings)
{
    private readonly Dictionary<TargetId, DeviceState> _devices = [];
    private bool _watching;
    private bool _scheduled;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) =>
        {
            _devices[f.Id] = new DeviceState(f.Root, f.Config, f.Session) { MarkerOnDisk = f.Adopted, MarkerEver = f.Adopted || f.HadMarker };
            if (!f.Online) Offline(f.Id, _devices[f.Id], turn);   // de una sesión guardada, y no está
            else if (f.Adopted) Ready(f.Id, _devices[f.Id], turn);
            Schedule(turn);
        });
        routes.Fact<TargetDisplaced>((f, turn) =>
        {
            if (_devices.TryGetValue(f.Id, out var device) && device.Connected) Offline(f.Id, device, turn);
        });
        routes.Fact<TargetReclaimed>((f, turn) =>
        {
            if (_devices.TryGetValue(f.Id, out var device) && !device.Connected) Back(f.Id, device, f.Root, f.How, turn);
        });
        routes.Fact<TargetRetired>((f, _) => _devices.Remove(f.Id));
        routes.Fact<SessionRenewed>(OnRenewed);
        routes.Command<PartLeft>((c, _) =>
        {
            if (_devices.TryGetValue(c.Target, out var device) && Paths.IsUnder(device.Root, c.Part))
                device.Leftovers.Add(Path.GetRelativePath(device.Root, c.Part));
        });
        routes.Fact<TransfersQueued>((f, turn) =>
        {
            foreach (var target in f.Transfers.Select(q => q.Transfer.TargetId).Distinct()) EnsureMarker(target, turn);
        });
        routes.Fact<TransferEnded>((f, _) =>
        {
            if (f.Ending != Ending.Completed || !_devices.TryGetValue(f.Transfer.TargetId, out var device)) return;
            device.Sample.Enqueue((f.Relative, f.Transfer.Length));
            if (device.Sample.Count > DeviceState.SampleSize) device.Sample.Dequeue();
        });
        routes.Command<WatchDue>((_, turn) =>
        {
            _scheduled = false;
            Watch(turn);
        });
        routes.Command<TargetsWatched>(OnWatched);
        routes.Fact<DeviceInDoubt>(OnDoubt);
        routes.Command<DeviceChecked>(OnChecked);
        routes.Command<MarkerWritten>(OnMarkerWritten);
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, device) in _devices) f.Draft.Of(id).IsConnected = device.Connected;
        });
        routes.Request<GetPlace, string?>((r, _) => _devices.TryGetValue(r.Target, out var d) && d.Connected ? d.Root : null);
        routes.Request<GetConnected, bool>((r, _) => _devices.TryGetValue(r.Target, out var d) && d.Connected);
    }

    private void Schedule(Turn turn)
    {
        if (_scheduled || _watching) return;
        _scheduled = true;
        turn.After(timings.TargetWatchEvery, new WatchDue());
    }

    private void Watch(Turn turn)
    {
        var looks = _devices
            .Where(d => d.Value.QuietUntil <= turn.Now)
            .Select(d => new TargetLook(d.Key, d.Value.Root, d.Value.Connected,
                ReadMarker: !d.Value.Connected || d.Value.MarkerOnDisk, [.. d.Value.Sample]))
            .ToList();
        if (looks.Count == 0)
        {
            Schedule(turn);
            return;
        }
        _watching = true;
        turn.Run(new WatchTargets(looks));
    }

    private void OnWatched(TargetsWatched watched, Turn turn)
    {
        _watching = false;
        foreach (var seen in watched.Seen)
        {
            if (!_devices.TryGetValue(seen.Target, out var device)) continue;
            if (seen.Root == RootAnswer.Unknown) device.QuietUntil = turn.Now + timings.ProbeBackoff;
            device.MarkerMissing = ConnectionRules.Missing(device.Connected && device.MarkerOnDisk, seen, device.MarkerMissing);
            var verdict = ConnectionRules.Judge(device.Connected, device.MarkerOnDisk, device.MarkerEver, device.Session, seen, device.MarkerMissing);
            switch (verdict)
            {
                case Verdict.Disconnect: Offline(seen.Target, device, turn); break;
                case Verdict.BackByMarker: Back(seen.Target, device, device.Root, ReconnectHow.Marker, turn); break;
                case Verdict.BackByPath: Back(seen.Target, device, device.Root, ReconnectHow.Path, turn); break;
            }
        }
        Schedule(turn);
    }

    /// <summary>Un intento falló: se vigila su destino (una vez aunque fallen muchos a la vez).</summary>
    private void OnDoubt(DeviceInDoubt doubt, Turn turn)
    {
        if (!_devices.TryGetValue(doubt.Target, out var device)) return;
        if (!device.Connected)
        {
            turn.Publish(new DeviceCheckDone(doubt.Target, Responds: false));
            return;
        }
        if (device.Checking) return;
        device.Checking = true;
        turn.Run(new CheckDevice(doubt.Target, device.Root));
    }

    private void OnChecked(DeviceChecked check, Turn turn)
    {
        if (!_devices.TryGetValue(check.Target, out var device)) return;
        device.Checking = false;
        if (!check.Responds && device.Connected) Offline(check.Target, device, turn);
        turn.Publish(new DeviceCheckDone(check.Target, check.Responds && device.Connected));
    }

    private void EnsureMarker(TargetId target, Turn turn)
    {
        if (!_devices.TryGetValue(target, out var device) || device.Marked || device.MarkerWriting || !device.Connected) return;
        device.MarkerWriting = true;
        turn.Run(new WriteMarker(target, device.Root, device.Session));
    }

    private void OnMarkerWritten(MarkerWritten written, Turn turn)
    {
        if (!_devices.TryGetValue(written.Target, out var device)) return;
        device.MarkerWriting = false;
        if (written.Written)
        {
            device.MarkerOnDisk = true;
            device.MarkerEver = true;
            device.MarkerMissing = 0;
            turn.Publish(new MarkerPlaced(written.Target));
        }
        // No la admite (lleno, solo lectura): se sigue sin ella. Si se acaba de ir, ya se verá al volver.
        else if (device.Connected) device.MarkerRefused = true;
        Ready(written.Target, device, turn);
    }

    /// <summary>Sesión nueva: su marca se reescribe (ya, si el dispositivo está y la tuvo; si no, antes del próximo fichero).</summary>
    private void OnRenewed(SessionRenewed renewed, Turn turn)
    {
        if (!_devices.TryGetValue(renewed.Target, out var device)) return;
        device.Session = renewed.Session;
        device.MarkerOnDisk = false;
        device.MarkerRefused = false;
        device.MarkerMissing = 0;
        device.Sample.Clear();
        Ready(renewed.Target, device, turn);
        if (device.MarkerEver) EnsureMarker(renewed.Target, turn);
    }

    private static void Offline(TargetId target, DeviceState device, Turn turn)
    {
        device.Connected = false;
        device.MarkerMissing = 0;
        turn.Publish(new TargetWentOffline(target, device.Root));
        Ready(target, device, turn);
    }

    private void Back(TargetId target, DeviceState device, string root, ReconnectHow how, Turn turn)
    {
        var old = device.Root;
        device.Root = root;
        device.Connected = true;
        device.MarkerMissing = 0;
        turn.Publish(new TargetCameBack(target, old, root, how));
        // Los parciales que no se pudieron quitar cuando se fue: se quitan ahora, en su raíz de ahora.
        if (device.Leftovers.Count > 0)
        {
            turn.Run(new CleanParts(root, [.. device.Leftovers]));
            device.Leftovers.Clear();
        }
        Ready(target, device, turn);
        EnsureMarker(target, turn);
    }

    private static void Ready(TargetId target, DeviceState device, Turn turn) =>
        turn.Publish(new TargetReadiness(target, device.Connected, device.Marked));
}
