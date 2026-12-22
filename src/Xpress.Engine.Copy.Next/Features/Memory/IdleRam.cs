using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Transfers;

namespace Xpress.Engine.Copy.Next.Features.Memory;

/// <summary>
/// Cuándo se devuelve al sistema la RAM que ya no hace falta: al llevar <see cref="After"/> sin copiar nada. Nunca mientras se copia:
/// devolverla para un momento todo el programa.
/// </summary>
internal sealed class IdleRam
{
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(2);

    private static readonly object Key = new();

    private readonly HashSet<TransferId> _copying = [];

    public void Register(Routes routes)
    {
        routes.Fact<TransferStarted>((f, turn) =>
        {
            if (_copying.Add(f.Transfer.Id) && _copying.Count == 1) turn.CancelTimer(Key);
        });
        routes.Fact<AttemptFailed>((f, turn) => Stopped(f.Transfer.Id, turn));
        routes.Fact<TransferRequeued>((f, turn) => Stopped(f.Transfer.Id, turn));
        routes.Fact<TransferEnded>((f, turn) => Stopped(f.Transfer.Id, turn));
        routes.Command<IdleDue>((_, turn) =>
        {
            if (_copying.Count == 0) turn.Run(new ReturnRam());
        });
    }

    private void Stopped(TransferId id, Turn turn)
    {
        if (_copying.Remove(id) && _copying.Count == 0) turn.After(After, new IdleDue(), Key);
    }
}

/// <summary>Devuelve la RAM al sistema (<see cref="ReturnRam"/>). Lo suelto ya no se usa, pero el recolector no lo devuelve hasta que quiere.</summary>
internal sealed class RamReturner(BackgroundWork work, BlockMemory kind)
{
    public void Register(Routes routes) => routes.Effect<ReturnRam>(_ => work.Track(Task.Run(() =>
    {
        // Con memoria nativa los trozos ya volvieron: basta con lo demás del motor, sin compactar.
        if (kind == BlockMemory.Managed) GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        else GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
    })));
}
