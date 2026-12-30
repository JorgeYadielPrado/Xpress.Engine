using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Marker;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Targets;

namespace Xpress.Engine.Copy.Features.Connection;

/// <summary>
/// Si cada destino está. Una sola sonda por destino, nunca una por fichero:
/// la vuelta periódica (<see cref="EngineTimings.TargetWatchEvery"/>) mira si siguen ahí y si volvieron
/// los desconectados; tras un error, una vigilancia corta (<see cref="EngineTimings.DeviceProbeWindow"/>)
/// dice si fue una desconexión. Desconectado, el destino para (como una pausa) y sus ficheros esperan sin
/// gastar intentos; vuelve solo con certeza (<see cref="TargetDoor"/>).
/// </summary>
internal sealed class ConnectionFeature(TargetRegistry targets, EngineTimings timings)
{
    private bool _watching;
    private bool _scheduled;

    public void Register(Routes routes)
    {
        routes.Fact<TargetRegistered>((f, turn) =>
        {
            if (targets.Find(f.Id) is not { } target)
            {
                return;
            }

            if (!f.Online)
            {
                Offline(target, turn);   // de una sesión guardada, y no está
            }
            else if (f.Adopted)
            {
                turn.Publish(TargetReadiness.Of(target));
            }

            Schedule(turn);
        });
        routes.Fact<TargetDisplaced>((f, turn) =>
        {
            if (targets.Find(f.Id) is { } target && target.IsConnected)
            {
                Offline(target, turn);
            }
        });
        routes.Fact<DeviceGone>((f, turn) =>
        {
            if (targets.Find(f.Target) is { IsConnected: true } target)
            {
                Offline(target, turn);
            }
        });
        routes.Fact<TargetReclaimed>((f, turn) =>
        {
            if (targets.Find(f.Id) is { } target && !target.IsConnected)
            {
                Back(target, f.Root, f.How, turn);
            }
        });
        routes.Command<PartLeft>((c, _) =>
        {
            if (targets.Find(c.Target) is { } target && DevicePath.IsInside(target.Device.Root, c.Part))
            {
                target.Watch.Leftovers.Add(DevicePath.Relative(target.Device.Root, c.Part));
            }
        });
        routes.Command<WatchDue>((_, turn) =>
        {
            _scheduled = false;
            Watch(turn);
        });
        routes.Command<TargetsWatched>(OnWatched);
        routes.Fact<DeviceInDoubt>(OnDoubt);
        routes.Command<DeviceChecked>(OnChecked);
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, target) in targets.All)
            {
                f.Draft.Of(id).IsConnected = target.IsConnected;
            }
        });
        routes.Request<GetPlace, string?>((r, _) => targets.Find(r.Target) is { } d && d.IsConnected ? d.Device.Root : null);
        routes.Request<GetConnected, bool>((r, _) => targets.Find(r.Target) is { } d && d.IsConnected);
    }

    private void Schedule(Turn turn)
    {
        if (_scheduled || _watching)
        {
            return;
        }

        _scheduled = true;
        turn.After(timings.TargetWatchEvery, new WatchDue());
    }

    private void Watch(Turn turn)
    {
        var looks = targets.All
            .Where(d => d.Value.Watch.QuietUntil <= turn.Now)
            .Select(d => new TargetLook(d.Key, d.Value.Device.Root, d.Value.IsConnected,
                ReadMarker: !d.Value.IsConnected || d.Value.Marked is not null || d.Value.IsUuidThere, d.Value.Proof.Files))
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
            if (targets.Find(seen.Target) is not { } target)
            {
                continue;
            }

            if (seen.Root == RootAnswer.Unknown)
            {
                target.Watch.QuietUntil = turn.Now + timings.ProbeBackoff;
            }

            target.Mark.Missing = TargetDoor.Missing(target, seen);
            var verdict = TargetDoor.Judge(target, seen);
            switch (verdict)
            {
                case Verdict.Disconnect:
                    Offline(target, turn);
                    break;
                case Verdict.BackByMarker:
                    Back(target, target.Device.Root, ReconnectHow.Marker, turn);
                    break;
                case Verdict.BackByUuid:
                    Back(target, target.Device.Root, ReconnectHow.Identity, turn);
                    break;
                case Verdict.BackByPath:
                    Back(target, target.Device.Root, ReconnectHow.Path, turn);
                    break;
            }

            // Se lo borraron con él puesto, y se sabe que es él.
            if (target.IsConnected && verdict != Verdict.Disconnect && seen.MarkerRead && seen.Uuid is null && target.IsUuidThere && seen.Marker == target.Marked)
            {
                target.LostUuid();
                turn.Publish(new UuidMissing(target.Id));
            }
        }
        Schedule(turn);
    }

    /// <summary>Un intento falló: se vigila su destino (una vez aunque fallen muchos a la vez).</summary>
    private void OnDoubt(DeviceInDoubt doubt, Turn turn)
    {
        if (targets.Find(doubt.Target) is not { } target)
        {
            return;
        }

        if (!target.IsConnected)
        {
            turn.Publish(new DeviceCheckDone(doubt.Target, Responds: false));
            return;
        }
        if (target.Watch.IsChecking)
        {
            return;
        }

        target.Watch.IsChecking = true;
        turn.Run(new CheckDevice(doubt.Target, target.Device.Root));
    }

    private void OnChecked(DeviceChecked check, Turn turn)
    {
        if (targets.Find(check.Target) is not { } target)
        {
            return;
        }

        target.Watch.IsChecking = false;
        if (!check.Responds && target.IsConnected)
        {
            Offline(target, turn);
        }

        turn.Publish(new DeviceCheckDone(check.Target, check.Responds && target.IsConnected));
    }

    private static void Offline(Target target, Turn turn)
    {
        target.Leave();
        turn.Publish(new TargetWentOffline(target.Id, target.Device.Root));
        turn.Publish(TargetReadiness.Of(target));
    }

    private static void Back(Target target, string root, ReconnectHow how, Turn turn)
    {
        var old = target.Device.Root;
        target.ComeBack(root);
        if (how is not ReconnectHow.Marker)
        {
            target.Mark.Outdated();   // se le reconoció sin su marca: se le vuelve a poner
        }

        turn.Publish(new TargetCameBack(target.Id, old, root, how));
        // Los parciales que no se pudieron quitar cuando se fue: se quitan ahora, en su raíz de ahora.
        if (target.Watch.Leftovers.Count > 0)
        {
            turn.Run(new CleanParts(root, [.. target.Watch.Leftovers]));
            target.Watch.Leftovers.Clear();
        }
        turn.Publish(TargetReadiness.Of(target));
    }
}
