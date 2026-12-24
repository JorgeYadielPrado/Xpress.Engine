using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Memory;

/// <summary>
/// Cuándo se devuelve al sistema la RAM que ya no hace falta: toda, al llevar <see cref="After"/> sin copiar nada; y mientras se copia,
/// cada <see cref="TrimEvery"/>, la que ya no se usa. Sin pedirlo, el recolector se la queda.
/// </summary>
internal sealed class IdleRam
{
    internal static readonly TimeSpan After = TimeSpan.FromSeconds(2);

    internal static readonly TimeSpan TrimEvery = TimeSpan.FromSeconds(5);

    private static readonly object _key = new();
    private static readonly object _trimKey = new();

    private readonly HashSet<TransferId> _copying = [];
    private bool _trimming;

    public void Register(Routes routes)
    {
        routes.Fact<TransferStarted>((f, turn) =>
        {
            if (!_copying.Add(f.Transfer.Id) || _copying.Count > 1)
            {
                return;
            }

            turn.CancelTimer(_key);
            if (_trimming)
            {
                return;
            }

            _trimming = true;
            turn.After(TrimEvery, new TrimDue(), _trimKey);
        });
        routes.Fact<AttemptFailed>((f, turn) => Stopped(f.Transfer.Id, turn));
        routes.Fact<TransferRequeued>((f, turn) => Stopped(f.Transfer.Id, turn));
        routes.Fact<TransferEnded>((f, turn) => Stopped(f.Transfer.Id, turn));
        routes.Command<IdleDue>((_, turn) =>
        {
            if (_copying.Count > 0)
            {
                return;
            }

            _trimming = false;
            turn.CancelTimer(_trimKey);
            turn.Run(new ReturnRam());
        });
        routes.Command<TrimDue>((_, turn) =>
        {
            turn.Run(new TrimRam());
            turn.After(TrimEvery, new TrimDue(), _trimKey);
        });
    }

    private void Stopped(TransferId id, Turn turn)
    {
        if (_copying.Remove(id) && _copying.Count == 0)
        {
            turn.After(After, new IdleDue(), _key);
        }
    }
}

/// <summary>Devuelve la RAM al sistema. Lo suelto ya no se usa, pero el recolector no lo devuelve hasta que quiere.</summary>
/// <param name="native">Los trozos son memoria nativa: al soltarlos ya volvieron.</param>
internal sealed class RamReturner(BackgroundWork work, Func<long, long> trim, bool native)
{
    /// <summary>Por menos no se para el programa.</summary>
    internal const long Worthwhile = 64L * 1024 * 1024;

    private long _collectedAt = GC.GetTotalAllocatedBytes();   // lo pedido hasta la última vez que se devolvió

    public void Register(Routes routes)
    {
        // En reposo también se recoge lo demás del motor; con memoria nativa basta con eso, sin compactar.
        routes.Effect<ReturnRam>(_ => work.Track(Task.Run(() => Collect(compact: !native))));
        routes.Effect<TrimRam>(_ => work.Track(Task.Run(() =>
        {
            // Lo soltado puede venir de los trozos guardados o de los discos aislados, que tienen los suyos por fichero.
            var trimmed = trim(Worthwhile) > 0 && !native;
            var allocated = GC.GetTotalAllocatedBytes();
            if (!trimmed && allocated - Interlocked.Read(ref _collectedAt) < Worthwhile)
            {
                return;
            }

            Interlocked.Exchange(ref _collectedAt, allocated);
            Collect(compact: !native);
        })));
    }

    public static void Collect(bool compact) =>
        GC.Collect(GC.MaxGeneration, compact ? GCCollectionMode.Aggressive : GCCollectionMode.Forced, blocking: true, compacting: compact);
}
