using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Watchdog;

/// <summary>
/// El vigilante: la red para lo que nadie previó. Toda transferencia abierta se mueve o tiene una razón para esperar; si durante
/// <paramref name="limit"/> no pasa ninguna de las dos cosas, algo se perdió por el camino. Entonces la suelta y vuelve a la
/// cola, sin gastar intentos. No sabe por qué se atascó ni necesita saberlo.
/// <list type="bullet">
/// <item><b>Copiándose sin avanzar:</b> primero se corta, como en una pausa. Si pasa otro tanto y ni así contesta, se da por
/// perdido a quien la copiaba.</item>
/// <item><b>Esperando sin razón:</b> nadie la tiene; vuelve a la cola.</item>
/// </list>
/// Con todo en marcha solo cuenta: no toca nada.
/// </summary>
internal sealed class WatchdogFeature(TimeSpan limit)
{
    /// <summary>Lo que se le da a un destino para avanzar: varias veces lo que se espera a que un disco conteste.</summary>
    public static TimeSpan LimitFor(TimeSpan stallTimeout) => TimeSpan.FromTicks(Math.Max(TimeSpan.FromMinutes(2).Ticks, stallTimeout.Ticks * 4));

    /// <summary>Un destino copiando, y desde cuándo no se mueve.</summary>
    private sealed record Still(long Written, HashSet<TransferId> Running, DateTimeOffset Since, bool Cut = false);

    private readonly Dictionary<TargetId, Still> _still = [];
    private readonly Dictionary<TransferId, DateTimeOffset> _forgotten = [];
    private readonly TimeSpan _every = limit / 12;
    private DateTimeOffset _last;
    private bool _scheduled;

    public void Register(Routes routes)
    {
        routes.Fact<TransfersQueued>((_, turn) =>
        {
            if (!_scheduled)
            {
                Schedule(turn);
            }
        });
        routes.Command<LookAround>((_, turn) =>
        {
            _scheduled = false;
            // La hora saltó: el equipo estuvo suspendido. Nadie pudo moverse; se empieza a contar otra vez.
            if (turn.Now - _last > _every * 3)
            {
                Restart();
            }

            var stock = new Stock();
            turn.Publish(new TakingStock(stock));
            turn.Publish(new StockTaken(stock));
        });
        routes.Fact<StockTaken>((f, turn) =>
        {
            LookAtRunning(f.Stock, turn);
            LookAtWaiting(f.Stock, turn);
            if (f.Stock.Open.Count > 0)
            {
                Schedule(turn);
            }
            else
            {
                Restart();
            }
        });
    }

    private void Schedule(Turn turn)
    {
        _scheduled = true;
        _last = turn.Now;
        turn.After(_every, new LookAround());
    }

    private void Restart()
    {
        _still.Clear();
        _forgotten.Clear();
    }

    private void LookAtRunning(Stock stock, Turn turn)
    {
        var running = stock.Open.Where(t => t.Running).GroupBy(t => t.Target).ToDictionary(g => g.Key, g => g.Select(t => t.Id).ToHashSet());
        foreach (var gone in _still.Keys.Where(t => !running.ContainsKey(t)).ToList())
        {
            _still.Remove(gone);
        }

        foreach (var (target, ids) in running)
        {
            var (written, mayRest) = stock.Targets.GetValueOrDefault(target);
            if (mayRest || !_still.TryGetValue(target, out var before) || before.Written != written || !before.Running.SetEquals(ids))
            {
                _still[target] = new Still(written, ids, turn.Now);
                continue;
            }
            if (turn.Now - before.Since < limit)
            {
                continue;
            }

            _still[target] = before with { Since = turn.Now, Cut = true };
            if (before.Cut)
            {
                turn.Run(new ForgetTarget(target));   // antes de que le llegue nada nuevo
            }

            turn.Publish(new StuckFound(target, [.. ids], Lost: before.Cut));
        }
    }

    private void LookAtWaiting(Stock stock, Turn turn)
    {
        var lonely = stock.Open.Where(t => !t.Running && !stock.HasReason(t.Id)).ToList();
        var ids = lonely.Select(t => t.Id).ToHashSet();
        foreach (var fine in _forgotten.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            _forgotten.Remove(fine);
        }

        foreach (var id in ids)
        {
            _forgotten.TryAdd(id, turn.Now);
        }

        foreach (var group in lonely.Where(t => turn.Now - _forgotten[t.Id] >= limit).GroupBy(t => t.Target))
        {
            foreach (var one in group)
            {
                _forgotten[one.Id] = turn.Now;
            }

            turn.Publish(new StuckFound(group.Key, [.. group.Select(t => t.Id)], Lost: true));
        }
    }
}
