using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Marker;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Session;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Targets;

/// <summary>
/// Los destinos registrados: raíz, configuración, sesión, identidad y alias. Decide quién es el dispositivo
/// que se registra (<see cref="TargetDoor"/>): uno que vuelve solo con certeza; si no, uno nuevo, y el de
/// antes espera al suyo. También reengancha a mano y empieza sesiones nuevas.
/// </summary>
internal sealed class TargetsFeature(TargetRegistry targets, DeviceCatalog devices, TimeSpan markerValidity, int sharedChunk)
{
    public void Register(Routes routes)
    {
        routes.Request<RegisterTarget, TargetId>(OnRegister);
        routes.Request<FindByIdentity, IReadOnlyList<IdentityCandidate>>((r, _) =>
            [.. targets.All.Where(t => TargetDoor.IsCandidate(t.Value, r.Identity, r.Damaged)).Select(t => new IdentityCandidate(t.Key, t.Value.Proof.Files))]);
        routes.Request<WhereIs, string?>((r, _) => targets.All.Values
            .Where(t => t.IsConnected && ((r.Session is { } session && t.IsKnownBy(session)) || (r.Uuid is { } uuid && t.IsUuidThere && t.Uuid == uuid)))
            .OrderByDescending(t => t.IsUuidThere && t.Uuid == r.Uuid).FirstOrDefault()?.Device.Root);
        routes.Request<ReconnectTarget, TextKey?>(OnReconnect);
        routes.Request<IdentifyTarget, TextKey?>(OnIdentify);
        routes.Command<SetIdentity>((c, _) => On(c.Target, t => t.Has(c.Identity)));
        routes.Request<ResetSession, (Guid?, TextKey?)>(OnReset);
        routes.Request<GetSession, Guid?>((r, _) => targets.Find(r.Target)?.Session);
        routes.Request<ListTargets, IReadOnlyList<TargetId>>((_, _) => [.. targets.All.Keys.OrderBy(id => id.Value)]);
        routes.Request<GetFolders, IReadOnlyList<(TargetId, string)>>((_, _) => [.. targets.All.Values.Where(t => t.IsConnected && t.Device.Can.IsFolder).Select(t => (t.Id, t.Device.Root))]);
        routes.Request<GetAlias, string?>((r, _) => targets.Find(r.Target)?.Alias);
        routes.Request<GetNames, IReadOnlyDictionary<TargetId, string>>((_, _) => targets.All.ToDictionary(t => t.Key, t => t.Value.Name));
        routes.Command<SetAlias>((c, turn) => On(c.Target, t =>
        {
            t.Alias = TargetMark.CleanAlias(c.Alias);
            turn.Publish(new AliasChanged(c.Target));
        }));
        routes.Request<RestoreTargets, IReadOnlyList<TargetId>>((r, turn) => [.. r.Targets.Select(t => Restore(t, turn))]);
        routes.Request<GetEmptyRoots, IReadOnlyList<(string, DeviceIdentity)>>((_, _) =>
            [.. targets.All.Values.Where(t => t is { IsConnected: true, Used: false }).Select(t => (t.Device.Root, t.Identity))]);
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, t) in targets.All)
            {
                var draft = f.Draft.Of(id);
                (draft.Session, draft.Root, draft.Config, draft.Device, draft.Alias) = (t.Session, t.Device.Root, t.Config with { WriteMode = t.WriteMode }, t.Device.Data with { Identity = t.Identity }, t.Alias);
                (draft.HadMarker, draft.Labels, draft.Uuid) = (t.OnlyByMark, t.Labels, t.IsUuidThere ? t.Uuid : null);
            }
        });
        routes.Command<SetLabels>((c, turn) => On(c.Target, t => Label(t, c.Labels, turn)));
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, t) in targets.All)
            {
                var draft = f.Draft.Of(id);
                (draft.Root, draft.Alias, draft.Labels, draft.Session) = (t.Device.Root, t.Alias, t.Labels, t.Session);
            }
        });
        routes.Request<SetWriteMode, TextKey?>((r, _) =>
        {
            if (targets.Find(r.Target) is not { } target)
            {
                return TextKey.UnknownTarget;
            }

            if (target.Config.Refuses(target.Device, r.Mode, sharedChunk) is { } why)
            {
                return why;
            }

            target.WriteMode = r.Mode;
            return null;
        });
        routes.Request<GetConfig, TargetConfig?>((r, _) => targets.Find(r.Target)?.Config);
        routes.Command<SetPriority>((c, turn) =>
        {
            if (targets.All.ContainsKey(c.Target))
            {
                turn.Publish(new TargetPriorityChanged(c.Target, c.Priority));
            }
        });
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var id in f.Transfers.Select(q => q.Transfer.TargetId).Distinct())
            {
                On(id, t => t.Used = true);
            }
        });
        routes.Fact<TransferEnded>((f, _) => On(f.Transfer.TargetId, t =>
        {
            if (f.Ending == Ending.Completed)
            {
                t.Proof.Add(f.Relative, f.Transfer.Length);
            }
        }));
    }

    private void On(TargetId id, Action<Target> change)
    {
        if (targets.Find(id) is { } target)
        {
            change(target);
        }
    }

    private static void Label(Target target, IReadOnlyDictionary<string, string> labels, Turn turn)
    {
        target.Labels = labels;
        turn.Publish(new TargetLabeled(target.Id, labels));
    }

    private TargetId OnRegister(RegisterTarget command, Turn turn)
    {
        var root = command.Device.Root;
        var identity = command.Device.Data.Identity;
        var valid = command.Marker is not null && (command.MarkedAt is not { } at || turn.Date - at <= markerValidity);
        var decision = TargetDoor.Decide(targets.All, new Newcomer(root, command.Marker, valid, identity)
        {
            Uuid = command.Uuid,
            Known = command.Known,
            Moved = command.Moved,
            IsSame = command.IsSame,
            Damaged = command.Damaged,
            Evidenced = command.Evidenced ?? [],
        });
        if (decision.Displaced is { } displaced)
        {
            turn.Publish(new TargetDisplaced(displaced));
        }

        switch (decision.Arrival)
        {
            case Arrival.Same:
                Arrives(targets.All[decision.Target!.Value], command);
                turn.Publish(new UuidMissing(decision.Target.Value));
                return decision.Target.Value;
            case Arrival.Back:
                Arrives(targets.All[decision.Target!.Value], command);
                turn.Publish(new TargetReclaimed(decision.Target!.Value, root, decision.How));
                return decision.Target.Value;
        }

        var target = targets.Add(command.Device, command.Config, decision.Adopt ?? Guid.NewGuid());
        var id = target.Id;
        if (decision.Adopt is not null)
        {
            target.Mark.Placed();
        }

        // El uuid de otro destino es una copia: se le pone el suyo.
        if (command.Uuid is { } uuid && !targets.All.Values.Any(t => t != target && t.IsUuidThere && t.Uuid == uuid))
        {
            target.IsNamed(uuid);
        }
        else if (command.Known is { } known && !targets.All.Values.Any(t => t != target && t.Uuid == known))
        {
            target.Is(known);
        }

        // La marca de otro que está conectado es una copia: no es suya.
        var isCopy = command.Marker is { } its && targets.All.Values.Any(t => t != target && t.IsConnected && t.IsKnownBy(its));
        if (!isCopy)
        {
            target.Mark.Brought = decision.Adopt is null ? command.Marker : null;
        }

        turn.Publish(new TargetRegistered(id, root, target.Config, target.Session, Adopted: decision.Adopt is not null, Identity: identity,
            IsClean: isCopy || (command.Marker is null && !command.Damaged)));
        if (decision.Adopt is { } adopted)
        {
            turn.Publish(new SessionAdopted(id, adopted, command.MarkedAt));
        }

        if (decision.Candidates is { } candidates)
        {
            turn.Publish(new Ambiguous(id, candidates));
        }

        if (decision.Twin is { } twin)
        {
            turn.Publish(new Duplicated(id, twin));
        }

        return id;
    }

    /// <summary>Es ese destino: se le habla por aquí, y su uuid es el que lleve. Si no lleva, se le pone.</summary>
    private static void Arrives(Target target, RegisterTarget command)
    {
        target.Arrives(command.Device);
        target.Has(command.Device.Data.Identity);
        Carries(target, command.Uuid);
    }

    private static void Carries(Target target, Guid? uuid)
    {
        if (uuid is { } its)
        {
            target.IsNamed(its);
        }
        else
        {
            target.LostUuid();
        }
    }

    /// <summary>
    /// Un destino de una sesión guardada. Si esa sesión ya está en el motor, es ese; si no, uno nuevo con ella.
    /// Un destino vacío que se registró en su raíz mientras tanto sobra.
    /// </summary>
    private TargetId Restore(FoundTarget found, Turn turn)
    {
        var saved = found.Saved;
        var target = targets.All.Values.FirstOrDefault(t => t.Session == saved.Session);
        if (target is null)
        {
            var root = DevicePath.Root(found.Root ?? saved.Root);
            var there = found.Root is null ? [] : ConnectedAt(root).ToList();
            var online = found.Root is not null && there.All(t => !t.Used);
            if (online)
            {
                foreach (var empty in there)
                {
                    Retire(empty.Id, turn);
                }
            }

            target = targets.Add(devices.Make(root, new DeviceData { Kind = saved.Kind, Identity = DeviceIdentity.From(saved.Identity) }), saved.Config, saved.Session, online);
            target.Alias = there.Select(t => t.Alias).FirstOrDefault(a => a is not null) ?? saved.Alias;
            if ((found.Seen.Uuid ?? saved.Uuid) is { } uuid)
            {
                target.IsNamed(uuid);
                if (online && found.Seen.Uuid is null)
                {
                    target.LostUuid();
                }
            }

            var isMarked = online && saved.HadMarker && found.Seen.Session == saved.Session;
            if (isMarked)
            {
                target.Mark.Placed();
            }
            else if (saved.HadMarker)
            {
                target.Mark.WasThere();
            }

            turn.Publish(new TargetRegistered(target.Id, root, target.Config, saved.Session, Adopted: isMarked, online, saved.HadMarker, target.Identity));
            if (saved.Labels is { Count: > 0 } labels)
            {
                Label(target, labels, turn);
            }
        }
        target.Used |= saved.Delivered.Count + saved.Pending.Count + saved.Failed.Count + saved.NoRoom.Count > 0;
        turn.Publish(new TargetRestored(target.Id, saved));
        return target.Id;
    }

    private IEnumerable<Target> ConnectedAt(string root) => targets.All.Values.Where(t => t.IsConnected && Paths.Comparer.Equals(t.Device.Root, root));

    private void Retire(TargetId id, Turn turn)
    {
        targets.Remove(id);
        turn.Publish(new TargetRetired(id));
    }

    /// <summary>A mano, solo uno desconectado, o el mismo disco por otro camino. Un destino que nunca tuvo trabajo en esa raíz sobra y se retira.</summary>
    private TextKey? OnReconnect(ReconnectTarget command, Turn turn)
    {
        if (targets.Find(command.Target) is not { } target)
        {
            return TextKey.UnknownTarget;
        }

        if (target.IsConnected && !command.IsSame)
        {
            return TextKey.TargetStillConnected;
        }

        var root = DevicePath.Root(command.Root);
        var there = ConnectedAt(root).Where(t => t != target).ToList();
        if (there.Exists(t => t.Used))
        {
            return TextKey.TargetPathInUse;
        }

        foreach (var empty in there)
        {
            Retire(empty.Id, turn);
        }

        if (target.IsConnected)
        {
            turn.Publish(new TargetDisplaced(command.Target));
        }

        Carries(target, command.Uuid);
        turn.Publish(new TargetReclaimed(command.Target, root, ReconnectHow.Manual));
        return null;
    }

    private TextKey? OnIdentify(IdentifyTarget command, Turn turn)
    {
        if (targets.Find(command.Target) is not { } target)
        {
            return TextKey.UnknownTarget;
        }

        var others = targets.All.Values.Where(t => t != target && t.Uuid == command.Uuid).ToList();
        if (others.Exists(t => t.IsConnected))
        {
            return TextKey.DeviceIsConnected;
        }

        if (target.Uuid == command.Uuid || !target.IsConnected)
        {
            return null;
        }

        if (target.Used || others.OrderBy(t => t.Work.IsEmpty).FirstOrDefault() is not { } its)
        {
            target.Is(command.Uuid);
            turn.Publish(new UuidMissing(target.Id));
            return null;
        }

        Retire(target.Id, turn);
        its.Arrives(target.Device);
        its.Has(target.Identity);
        its.LostUuid();
        turn.Publish(new TargetReclaimed(its.Id, target.Device.Root, ReconnectHow.Manual));
        return null;
    }

    private (Guid?, TextKey?) OnReset(ResetSession command, Turn turn)
    {
        if (targets.Find(command.Target) is not { } target)
        {
            return (null, TextKey.UnknownTarget);
        }

        if (!target.Work.IsEmpty)
        {
            return (null, TextKey.TargetHasWork);
        }

        target.Renew(Guid.NewGuid());
        turn.Publish(new SessionRenewed(command.Target, target.Session));
        return (target.Session, null);
    }
}
