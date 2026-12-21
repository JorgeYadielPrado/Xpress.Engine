using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Targets;

/// <summary>
/// Los destinos registrados: su raíz y su configuración (la primera vez; registrar la misma raíz otra
/// vez no la cambia). Lo demás de un destino (pausa, conexión)
/// llega en otras fases.
/// </summary>
internal sealed class TargetsFeature
{
    private readonly Dictionary<string, TargetId> _byRoot = new(Paths.Comparer);
    private int _lastId;

    public void Register(Routes routes)
    {
        routes.Request<RegisterTarget, TargetId>(OnRegister);
        routes.Command<SetPriority>((c, turn) =>
        {
            if (c.Target.Value > 0 && c.Target.Value <= _lastId) turn.Publish(new TargetPriorityChanged(c.Target, c.Priority));
        });
    }

    private TargetId OnRegister(RegisterTarget command, Turn turn)
    {
        var root = Path.TrimEndingDirectorySeparator(command.Root);
        if (_byRoot.TryGetValue(root, out var known)) return known;
        var id = new TargetId(++_lastId);
        _byRoot[root] = id;
        turn.Publish(new TargetRegistered(id, root, command.Config));
        return id;
    }
}
