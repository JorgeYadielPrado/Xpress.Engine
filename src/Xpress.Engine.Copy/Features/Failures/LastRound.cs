namespace Xpress.Engine.Copy.Features.Failures;

/// <summary>
/// La última vuelta: lo que falló por algo pasajero se aparta, y cuando a su destino no le queda otra cosa de esa tirada se intenta una
/// vez más. Para entonces lo que estorbaba puede haber pasado. Una sola: si vuelve a fallar, falla.
/// </summary>
internal sealed class LastRound
{
    private sealed class Lot
    {
        public HashSet<TransferId> Open { get; } = [];
        public List<TransferId> Aside { get; } = [];
    }

    private readonly Dictionary<(JobId, TargetId), Lot> _lots = [];
    private readonly HashSet<TransferId> _had = [];

    /// <summary>Los que esperan a que acabe lo demás.</summary>
    public IEnumerable<TransferId> Aside => _lots.Values.SelectMany(l => l.Aside);

    public void Opens(TransferInfo info)
    {
        if (!_lots.TryGetValue((info.JobId, info.TargetId), out var lot))
        {
            _lots[(info.JobId, info.TargetId)] = lot = new Lot();
        }

        lot.Open.Add(info.Id);
    }

    /// <summary>Se aparta para el final. False si ya tuvo su vuelta.</summary>
    public bool SetAside(TransferInfo info)
    {
        if (!_lots.TryGetValue((info.JobId, info.TargetId), out var lot) || !_had.Add(info.Id))
        {
            return false;
        }

        lot.Aside.Add(info.Id);
        return true;
    }

    public void Ends(TransferInfo info)
    {
        _had.Remove(info.Id);
        if (!_lots.TryGetValue((info.JobId, info.TargetId), out var lot))
        {
            return;
        }

        lot.Open.Remove(info.Id);
        lot.Aside.Remove(info.Id);
        if (lot.Open.Count == 0)
        {
            _lots.Remove((info.JobId, info.TargetId));
        }
    }

    /// <summary>Si solo quedan los apartados, les toca: los devuelve, una vez.</summary>
    public IReadOnlyList<TransferId> TakeIfDone(TransferInfo info)
    {
        if (!_lots.TryGetValue((info.JobId, info.TargetId), out var lot) || lot.Aside.Count == 0 || lot.Aside.Count < lot.Open.Count)
        {
            return [];
        }

        List<TransferId> now = [.. lot.Aside];
        lot.Aside.Clear();
        return now;
    }
}
