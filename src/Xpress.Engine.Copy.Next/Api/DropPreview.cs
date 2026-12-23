using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Sync;

namespace Xpress.Engine.Copy.Next;

/// <summary>Lo que haría una tirada, sin hacerla: para confirmar antes, o para saber dónde quedaría cada cosa.</summary>
internal sealed class DropPreview
{
    private readonly CopyStarter _starter;
    private readonly SyncPreview _sync;
    private readonly DropPlacer _placer;

    internal DropPreview(CopyStarter starter, SyncPreview sync, DropPlacer placer) => (_starter, _sync, _placer) = (starter, sync, placer);

    /// <summary>
    /// Lo que haría esa tirada en cada destino: qué se borraría, qué se movería y qué se copiaría. Para confirmar antes, porque borrar no se deshace.
    /// </summary>
    public Task<IReadOnlyList<SyncPlan>> PlanSyncAsync(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return _sync.PlanAsync(_starter.Check(paths, targets, options), [.. targets.Select(t => t.Id).Distinct()], options, cancel);
    }

    /// <summary>
    /// Dónde quedaría cada fichero de esa tirada en cada destino, con la misma estructura con la que se copiaría. Recorre lo tirado; los destinos no los mira.
    /// </summary>
    public Task<IReadOnlyList<DropPlaces>> PlacesAsync(IReadOnlyList<string> paths, IReadOnlyList<CopyTarget> targets, CopyOptions options, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        return _placer.PlaceAsync(_starter.Check(paths, targets, options), [.. targets.Distinct()], options, cancel);
    }
}
