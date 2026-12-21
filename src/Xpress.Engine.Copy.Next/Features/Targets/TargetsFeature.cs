using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Connection;

namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>
/// Los destinos registrados: su raíz, su configuración y su sesión. Registrar una raíz conocida da el
/// mismo destino si su raíz tiene su marca, o si sigue conectado y aún no la dejó. Si no, otro
/// dispositivo ocupa la ruta: es un destino nuevo, y el viejo se da por desconectado y espera al suyo.
/// </summary>
internal sealed class TargetsFeature
{
    private readonly Dictionary<string, TargetId> _byRoot = new(Paths.Comparer);
    private readonly Dictionary<TargetId, Guid> _sessions = [];
    private readonly HashSet<TargetId> _offline = [];
    private readonly HashSet<TargetId> _marked = [];
    private int _lastId;

    public void Register(Routes routes)
    {
        routes.Request<RegisterTarget, TargetId>(OnRegister);
        routes.Request<GetSession, Guid?>((r, _) => _sessions.TryGetValue(r.Target, out var s) ? s : null);
        routes.Command<SetPriority>((c, turn) =>
        {
            if (_sessions.ContainsKey(c.Target)) turn.Publish(new TargetPriorityChanged(c.Target, c.Priority));
        });
        routes.Fact<TargetWentOffline>((f, _) => _offline.Add(f.Target));
        routes.Fact<TargetCameBack>((f, _) => _offline.Remove(f.Target));
        routes.Fact<MarkerPlaced>((f, _) => _marked.Add(f.Target));
    }

    private TargetId OnRegister(RegisterTarget command, Turn turn)
    {
        var root = Path.TrimEndingDirectorySeparator(command.Root);
        if (_byRoot.TryGetValue(root, out var known))
        {
            var itsMarker = command.Marker == _sessions[known];
            if (!_offline.Contains(known))
            {
                // Conectado: es él, salvo que ya dejara su marca y la de ahora no sea la suya.
                if (itsMarker || !_marked.Contains(known)) return known;
                turn.Publish(new TargetDisplaced(known));
            }
            else if (itsMarker)
            {
                turn.Publish(new TargetReclaimed(known, root));
                return known;
            }
        }
        var id = new TargetId(++_lastId);
        var session = Guid.NewGuid();
        _byRoot[root] = id;
        _sessions[id] = session;
        turn.Publish(new TargetRegistered(id, root, command.Config, session));
        return id;
    }
}
