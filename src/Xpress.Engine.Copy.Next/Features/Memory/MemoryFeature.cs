using Xpress.Engine.Copy.Next.Core;

namespace Xpress.Engine.Copy.Next.Features.Memory;

/// <summary>
/// La dueña de los valores de memoria vigentes. El techo de RAM se fija al crear el motor (los búferes
/// ya se reparten con él): un cambio de techo se guarda como objetivo y se avisa de que hace falta crear
/// el motor otra vez; lo demás cambia al momento.
/// </summary>
internal sealed class MemoryFeature(MemoryProfile created)
{
    private readonly long _ceiling = created.SharedRam;
    private MemoryProfile _current = created;

    public void Register(Routes routes)
    {
        routes.Request<GetMemory, MemoryProfile>((_, _) => _current);
        routes.Request<ApplyMemory, bool>(OnApply);
    }

    private bool OnApply(ApplyMemory command, Turn turn)
    {
        _current = command.Profile;
        turn.Publish(new MemoryChanged(_current with { SharedRam = _ceiling }));
        return command.Profile.SharedRam != _ceiling;
    }
}
