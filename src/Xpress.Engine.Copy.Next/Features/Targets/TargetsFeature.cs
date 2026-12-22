using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;
using Xpress.Engine.Copy.Next.Features.Progress;
using Xpress.Engine.Copy.Next.Features.Session;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>
/// Los destinos registrados: raíz, configuración, sesión, identidad y alias. Decide quién es el dispositivo
/// que se registra (<see cref="TargetRules"/>): uno que vuelve solo con certeza; si no, uno nuevo, y el de
/// antes espera al suyo. También reengancha a mano y empieza sesiones nuevas.
/// </summary>
internal sealed class TargetsFeature(TimeSpan markerValidity)
{
    private readonly Dictionary<TargetId, RegisteredTarget> _targets = [];
    private int _lastId;

    public void Register(Routes routes)
    {
        routes.Request<RegisterTarget, TargetId>(OnRegister);
        routes.Request<FindByIdentity, IReadOnlyList<IdentityCandidate>>((r, _) =>
            [.. _targets.Where(t => TargetRules.IsCandidate(t.Value, r.Identity)).Select(t => new IdentityCandidate(t.Key, [.. t.Value.Sample]))]);
        routes.Request<ReconnectTarget, TextKey?>(OnReconnect);
        routes.Request<ResetSession, (Guid?, TextKey?)>(OnReset);
        routes.Request<GetSession, Guid?>((r, _) => _targets.TryGetValue(r.Target, out var t) ? t.Session : null);
        routes.Request<ListTargets, IReadOnlyList<TargetId>>((_, _) => [.. _targets.Keys.OrderBy(id => id.Value)]);
        routes.Request<GetAlias, string?>((r, _) => _targets.TryGetValue(r.Target, out var t) ? t.Alias : null);
        routes.Request<GetNames, IReadOnlyDictionary<TargetId, string>>((_, _) => _targets.ToDictionary(t => t.Key, t => t.Value.Alias ?? t.Value.Root));
        routes.Command<SetAlias>((c, turn) => On(c.Target, t =>
        {
            t.Alias = string.IsNullOrWhiteSpace(c.Alias) ? null : c.Alias.Trim().ToUpperInvariant();
            turn.Publish(new AliasChanged(c.Target));
        }));
        routes.Request<RestoreTargets, IReadOnlyList<TargetId>>((r, turn) => [.. r.Targets.Select(t => Restore(t, turn))]);
        routes.Request<GetEmptyRoots, IReadOnlyList<string>>((_, _) => [.. _targets.Values.Where(t => t is { Connected: true, Used: false }).Select(t => t.Root)]);
        routes.Fact<Collecting>((f, _) =>
        {
            foreach (var (id, t) in _targets)
            {
                var draft = f.Draft.Of(id);
                (draft.Session, draft.Root, draft.Config, draft.Identity, draft.Alias) = (t.Session, t.Root, t.Config, t.Identity, t.Alias);
                draft.HadMarker = TargetRules.HadMarker(t);
            }
        });
        routes.Command<SetLabels>((c, turn) => On(c.Target, _ => turn.Publish(new TargetLabeled(c.Target, c.Labels))));
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (id, t) in _targets) (f.Draft.Of(id).Root, f.Draft.Of(id).Alias) = (t.Root, t.Alias);
        });
        routes.Command<SetPriority>((c, turn) =>
        {
            if (_targets.ContainsKey(c.Target)) turn.Publish(new TargetPriorityChanged(c.Target, c.Priority));
        });
        routes.Fact<TargetWentOffline>((f, _) => On(f.Target, t => t.Connected = false));
        routes.Fact<TargetCameBack>((f, _) => On(f.Target, t =>
        {
            t.Connected = true;
            t.Root = f.NewRoot;
        }));
        routes.Fact<MarkerPlaced>((f, _) => On(f.Target, t => t.MarkerOnDisk = t.MarkerEver = true));
        routes.Fact<TransfersQueued>((f, _) =>
        {
            foreach (var queued in f.Transfers) On(queued.Transfer.TargetId, t => t.Used = true);
            foreach (var group in f.Transfers.GroupBy(q => q.Transfer.TargetId)) On(group.Key, t => t.Open += group.Count());
        });
        routes.Fact<TransferEnded>((f, _) => On(f.Transfer.TargetId, t =>
        {
            if (f.WasQueued) t.Open--;
            if (f.Ending != Ending.Completed) return;
            t.Sample.Enqueue((f.Relative, f.Transfer.Length));
            if (t.Sample.Count > RegisteredTarget.SampleSize) t.Sample.Dequeue();
        }));
    }

    private void On(TargetId id, Action<RegisteredTarget> change)
    {
        if (_targets.TryGetValue(id, out var target)) change(target);
    }

    private TargetId OnRegister(RegisterTarget command, Turn turn)
    {
        var root = Path.TrimEndingDirectorySeparator(command.Root);
        var identity = command.Identity ?? DeviceIdentity.Empty;
        var valid = command.Marker is not null && (command.MarkedAt is not { } at || turn.Now - at <= markerValidity);
        var decision = TargetRules.Decide(_targets, root, command.Marker, valid, identity, command.Evidenced ?? []);
        if (decision.Displaced is { } displaced) turn.Publish(new TargetDisplaced(displaced));
        switch (decision.Arrival)
        {
            case Arrival.Same:
                return decision.Target!.Value;
            case Arrival.Back:
                turn.Publish(new TargetReclaimed(decision.Target!.Value, root, decision.How));
                return decision.Target.Value;
        }

        var id = new TargetId(++_lastId);
        var session = decision.Adopt ?? Guid.NewGuid();
        _targets[id] = new RegisteredTarget(root, command.Config, session, identity)
        {
            MarkerOnDisk = decision.Adopt is not null,
            MarkerEver = decision.Adopt is not null,
        };
        turn.Publish(new TargetRegistered(id, root, command.Config, session, Adopted: decision.Adopt is not null, Identity: identity));
        if (decision.Adopt is { } adopted) turn.Publish(new SessionAdopted(id, adopted, command.MarkedAt));
        if (decision.Candidates is { } candidates) turn.Publish(new Ambiguous(id, candidates));
        if (decision.Twin is { } twin) turn.Publish(new Duplicated(id, twin));
        return id;
    }

    /// <summary>
    /// Un destino de una sesión guardada. Si esa sesión ya está en el motor, es ese; si no, uno nuevo con ella.
    /// Un destino vacío que se registró en su raíz mientras tanto sobra.
    /// </summary>
    private TargetId Restore(FoundTarget found, Turn turn)
    {
        var saved = found.Saved;
        var id = _targets.Where(t => t.Value.Session == saved.Session).Select(t => t.Key).FirstOrDefault();
        if (id == default)
        {
            var root = Path.TrimEndingDirectorySeparator(found.Root ?? saved.Root);
            var there = found.Root is null ? [] : _targets.Where(t => t.Value.Connected && Paths.Comparer.Equals(t.Value.Root, root)).ToList();
            var online = found.Root is not null && there.All(t => !t.Value.Used);
            if (online) foreach (var (empty, _) in there) Retire(empty, turn);
            id = new TargetId(++_lastId);
            _targets[id] = new RegisteredTarget(root, saved.Config, saved.Session, DeviceIdentity.From(saved.Identity))
            {
                Connected = online, Alias = saved.Alias, MarkerEver = saved.HadMarker, MarkerOnDisk = online && saved.HadMarker,
            };
            turn.Publish(new TargetRegistered(id, root, saved.Config, saved.Session, Adopted: online && saved.HadMarker, online, saved.HadMarker, _targets[id].Identity));
        }
        _targets[id].Used |= saved.Delivered.Count + saved.Pending.Count + saved.Failed.Count + saved.NoRoom.Count > 0;
        turn.Publish(new TargetRestored(id, saved));
        return id;
    }

    private void Retire(TargetId id, Turn turn)
    {
        _targets.Remove(id);
        turn.Publish(new TargetRetired(id));
    }

    /// <summary>A mano, solo uno desconectado. Un destino que nunca tuvo trabajo en esa raíz sobra y se retira.</summary>
    private TextKey? OnReconnect(ReconnectTarget command, Turn turn)
    {
        if (!_targets.TryGetValue(command.Target, out var target)) return TextKey.UnknownTarget;
        if (target.Connected) return TextKey.TargetStillConnected;
        var root = Path.TrimEndingDirectorySeparator(command.Root);
        var there = _targets.Where(t => t.Key != command.Target && t.Value.Connected && Paths.Comparer.Equals(t.Value.Root, root)).ToList();
        if (there.Any(t => t.Value.Used)) return TextKey.TargetPathInUse;
        foreach (var (id, _) in there) Retire(id, turn);
        turn.Publish(new TargetReclaimed(command.Target, root, ReconnectHow.Manual));
        return null;
    }

    private (Guid?, TextKey?) OnReset(ResetSession command, Turn turn)
    {
        if (!_targets.TryGetValue(command.Target, out var target)) return (null, TextKey.UnknownTarget);
        if (target.Open > 0) return (null, TextKey.TargetHasWork);
        target.Session = Guid.NewGuid();
        target.MarkerOnDisk = false;
        target.Sample.Clear();
        turn.Publish(new SessionRenewed(command.Target, target.Session));
        return (target.Session, null);
    }
}
