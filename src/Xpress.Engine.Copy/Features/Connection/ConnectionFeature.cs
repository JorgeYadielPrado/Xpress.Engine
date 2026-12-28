using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Jobs;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Connection;

/// <summary>
/// Si cada destino está. Una sola sonda por destino, nunca una por fichero:
/// la vuelta periódica (<see cref="EngineTimings.TargetWatchEvery"/>) mira si siguen ahí y si volvieron
/// los desconectados; tras un error, una vigilancia corta (<see cref="EngineTimings.DeviceProbeWindow"/>)
/// dice si fue una desconexión. Desconectado, el destino para (como una pausa) y sus ficheros esperan sin
/// gastar intentos; vuelve solo con certeza (<see cref="TargetDoor"/>). También deja la marca de
/// sesión en cuanto se conecta (si ya trae otra, antes del primer fichero), y en ella su alias y la nota del cliente.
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
                Ready(target, turn);
            }
            else if (f.IsClean && target.Device.Can.IsFolder && !target.IsMarked)
            {
                Write(target, turn);   // desde ya: si cambia de letra o lo quitan, se sabe cuál es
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
        routes.Fact<SessionRenewed>(OnRenewed);
        routes.Command<PartLeft>((c, _) =>
        {
            if (targets.Find(c.Target) is { } target && DevicePath.IsInside(target.Device.Root, c.Part))
            {
                target.Watch.Leftovers.Add(DevicePath.Relative(target.Device.Root, c.Part));
            }
        });
        // Desde que se le tira algo: si todo se cae antes de su primer fichero, al volver se le reconoce por ella.
        routes.Fact<PathsToPlan>((f, turn) =>
        {
            foreach (var id in f.Targets.Distinct())
            {
                EnsureMarker(id, turn);
            }
        });
        routes.Fact<TransfersQueued>((f, turn) =>
        {
            foreach (var id in f.Transfers.Select(q => q.Transfer.TargetId).Distinct())
            {
                EnsureMarker(id, turn);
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
        routes.Command<MarkerWritten>(OnMarkerWritten);
        routes.Fact<AliasChanged>((f, turn) =>
        {
            if (targets.Find(f.Target) is { } target)
            {
                target.Mark.IsAliasRefused = false;
                Rewrite(target, turn);
            }
        });
        routes.Command<SetNote>((c, turn) =>
        {
            if (targets.Find(c.Target) is not { } target)
            {
                return;
            }

            target.Mark.Note = c.Note;
            Rewrite(target, turn);
        });
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, target) in targets.All)
            {
                var draft = f.Draft.Of(id);
                (draft.IsConnected, draft.CarriesAlias) = (target.IsConnected, target.CarriesAlias);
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
                ReadMarker: !d.Value.IsConnected || d.Value.Marked is not null, d.Value.Proof.Files))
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
                case Verdict.BackByPath:
                    Back(target, target.Device.Root, ReconnectHow.Path, turn);
                    break;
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

    private void EnsureMarker(TargetId id, Turn turn)
    {
        if (targets.Find(id) is not { } target || target.IsMarked)
        {
            return;
        }

        target.Mark.IsNeeded = true;
        if (target.Mark.IsWriting || !target.IsConnected)
        {
            return;
        }

        Write(target, turn);
    }

    /// <summary>
    /// Un alias o una nota nuevos se llevan a la marca que ya está. Sin marca todavía, irán con ella; sin el aparato, cuando vuelva. A uno que
    /// trae la de otra copia, un alias se le escribe ya, sin quitarle esa copia.
    /// </summary>
    private static void Rewrite(Target target, Turn turn)
    {
        var mark = target.Mark;
        if (target.IsConnected && !mark.IsWriting && ((mark.IsOnDevice && mark.Note is not null) || (target.Marked is not null && mark.Alias != target.Alias && !mark.IsAliasRefused)))
        {
            Write(target, turn, mark.IsOnDevice ? null : mark.Brought);
        }
    }

    private static void Write(Target target, Turn turn, Guid? brought = null)
    {
        var session = brought ?? target.Session;
        target.Mark.IsWriting = true;
        turn.Run(new WriteMarker(target.Id, target.Device.Root, session, target.Alias, target.Mark.Note));
    }

    private void OnMarkerWritten(MarkerWritten written, Turn turn)
    {
        var asked = written.Asked;
        if (targets.Find(asked.Target) is not { } target)
        {
            return;
        }

        target.Mark.IsWriting = false;
        // Si el aparato no los guarda, no se insiste: ni el alias ni la nota frenan nada.
        target.Mark.IsAliasRefused = !written.Written && asked.Alias == target.Alias;
        if (written.Written)
        {
            target.Mark.Alias = asked.Alias;
        }

        if (target.Mark.Note == asked.Note && target.IsConnected)
        {
            target.Mark.Note = null;
        }

        if (asked.Session == target.Mark.Brought)
        {
            if (target.Mark.IsNeeded)
            {
                EnsureMarker(target.Id, turn);   // se le tiró algo mientras
            }
            else
            {
                Rewrite(target, turn);
            }

            return;
        }

        if (asked.Session != target.Session)
        {
            EnsureMarker(target.Id, turn);   // empezó otra sesión mientras se escribía
            return;
        }
        if (!target.Mark.IsOnDevice)
        {
            FirstWritten(target, written.Written, turn);
        }

        Rewrite(target, turn);
    }

    private static void FirstWritten(Target target, bool isThere, Turn turn)
    {
        if (isThere)
        {
            target.Mark.Placed();
            turn.Publish(new MarkerPlaced(target.Id));
        }
        // No la admite (lleno, solo lectura): se sigue sin ella. Si se acaba de ir, ya se verá al volver.
        else if (target is { IsConnected: true, Mark.IsNeeded: true })
        {
            target.Mark.Refused();
        }

        Ready(target, turn);
    }

    /// <summary>Sesión nueva: su marca se reescribe (ya, si el dispositivo está y la tuvo; si no, antes del próximo fichero).</summary>
    private void OnRenewed(SessionRenewed renewed, Turn turn)
    {
        if (targets.Find(renewed.Target) is not { } target)
        {
            return;
        }

        Ready(target, turn);
        if (target.Mark.WasEver)
        {
            EnsureMarker(renewed.Target, turn);
        }
    }

    private static void Offline(Target target, Turn turn)
    {
        target.Leave();
        turn.Publish(new TargetWentOffline(target.Id, target.Device.Root));
        Ready(target, turn);
    }

    private void Back(Target target, string root, ReconnectHow how, Turn turn)
    {
        var old = target.Device.Root;
        target.ComeBack(root);
        turn.Publish(new TargetCameBack(target.Id, old, root, how));
        // Los parciales que no se pudieron quitar cuando se fue: se quitan ahora, en su raíz de ahora.
        if (target.Watch.Leftovers.Count > 0)
        {
            turn.Run(new CleanParts(root, [.. target.Watch.Leftovers]));
            target.Watch.Leftovers.Clear();
        }
        Ready(target, turn);
        EnsureMarker(target.Id, turn);
        target.Mark.IsAliasRefused = false;
        Rewrite(target, turn);
    }

    private static void Ready(Target target, Turn turn) =>
        turn.Publish(new TargetReadiness(target.Id, target.IsConnected, target.IsMarked));
}
