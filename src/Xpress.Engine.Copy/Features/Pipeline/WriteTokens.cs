using System.Collections.Concurrent;
using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// El token de cada escritura en marcha o encadenada: se crea al pedirla (en el hilo del coordinador) y
/// se corta por transferencia (cancelar) o por destino (pausa en el acto). Lo cortado contesta con
/// <c>WriteFailed</c> cancelado; quien lo cortó decide si vuelve a la cola o termina. Pieza hoja segura
/// entre hilos. Cortar nunca dispara las continuaciones en el hilo que corta (<c>CancelAsync</c>).
/// </summary>
internal sealed class WriteTokens(BackgroundWork work, CancellationToken closing)
{
    private readonly ConcurrentDictionary<TransferId, (TargetId Target, CancellationTokenSource Source)> _open = new();

    private readonly ConcurrentDictionary<TransferId, bool> _keeps = new();

    /// <summary>Se cortó para dejar paso: lo escrito se conserva.</summary>
    public bool Keeps(TransferId id) => _keeps.ContainsKey(id);

    /// <summary>Corta lo de un destino que estorba.</summary>
    /// <param name="keep">Sin perder lo escrito.</param>
    public void MakeWay(TargetId target, bool keep)
    {
        foreach (var (id, open) in _open.Where(o => o.Value.Target == target))
        {
            if (keep)
            {
                _keeps[id] = true;
            }

            Cut(open.Source);
        }
    }

    public void Register(Routes routes)
    {
        routes.Effect<StopTarget>(stop =>
        {
            foreach (var (id, open) in _open)
            {
                if (open.Target != stop.Target)
                {
                    continue;
                }

                _keeps.TryRemove(id, out var _);
                Cut(open.Source);
            }
        });
        routes.Effect<StopTransfer>(stop =>
        {
            _keeps.TryRemove(stop.Id, out var _);
            if (_open.TryGetValue(stop.Id, out var open))
            {
                Cut(open.Source);
            }
        });
    }

    /// <summary>El token de una escritura nueva (también corta al cerrar el motor).</summary>
    public CancellationToken Open(TransferId id, TargetId target)
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(closing);
        _open[id] = (target, source);
        return source.Token;
    }

    /// <summary>La escritura terminó, de la forma que sea.</summary>
    public void Close(TransferId id)
    {
        _keeps.TryRemove(id, out var _);
        if (_open.TryRemove(id, out var open))
        {
            open.Source.Dispose();
        }
    }

    private void Cut(CancellationTokenSource source)
    {
        try
        {
            work.Track(source.CancelAsync());
        }
        catch (ObjectDisposedException)
        {
            // Ya terminó y se cerró: no hay nada que cortar.
        }
    }
}
