using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Progress;

namespace Xpress.Engine.Copy.Next.Features.Memory;

/// <summary>
/// La dueña de los valores de memoria vigentes. El techo de RAM se fija al crear el motor (los búferes
/// ya se reparten con él): un cambio de techo se guarda como objetivo y se avisa de que hace falta crear
/// el motor otra vez; lo demás cambia al momento. También mira cada segundo la RAM libre del sistema
/// (<see cref="FreeRamChanged"/>).
/// </summary>
internal sealed class MemoryFeature(MemoryProfile created)
{
    /// <summary>Cada cuánto se mira la RAM libre del sistema.</summary>
    internal static readonly TimeSpan SampleEvery = TimeSpan.FromSeconds(1);

    private static readonly object SampleKey = new();

    private readonly long _ceiling = created.SharedRam;
    private MemoryProfile _current = created;
    private long? _free;

    public void Register(Routes routes)
    {
        routes.Request<GetMemory, MemoryProfile>((_, _) => _current);
        routes.Request<ApplyMemory, bool>(OnApply);
        routes.Command<SampleFreeRam>((_, turn) => turn.Run(new ReadFreeRam()));
        routes.Command<FreeRamRead>((read, turn) =>
        {
            _free = read.Bytes;
            turn.Publish(new FreeRamChanged(read.Bytes));
            turn.After(SampleEvery, new SampleFreeRam(), SampleKey);
        });
        routes.Fact<PhotoTaken>((f, _) => f.Draft.SystemFreeRam = _free);
    }

    private bool OnApply(ApplyMemory command, Turn turn)
    {
        _current = command.Profile;
        turn.Publish(new MemoryChanged(_current with { SharedRam = _ceiling }));
        return command.Profile.SharedRam != _ceiling;
    }
}
