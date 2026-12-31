using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Failures;

/// <summary>
/// Los orígenes que se van. Cuando algo falla se mira primero si su origen sigue ahí; si no, lo suyo espera sin gastar intentos y sin
/// límite, no se le pide nada más, y al volver sigue solo. También se espera al de algo tirado que no se pudo ni recorrer. Una sonda por
/// volumen, no por fichero. Al que no va a volver (<see cref="DeviceAbilities.ComesBack"/>: un celular) no se le espera.
/// </summary>
internal sealed class LostSources(TimeSpan probeEvery)
{
    /// <summary>De qué volumen se lee cada transferencia abierta, y cuántas hay de cada uno.</summary>
    private readonly Dictionary<TransferId, string> _volumes = [];
    private readonly Dictionary<string, int> _open = new(Paths.Comparer);

    private readonly Dictionary<string, SourceWatch> _watches = new(Paths.Comparer);

    // Los que hacen falta para recorrer algo tirado.
    private readonly HashSet<string> _wanted = new(Paths.Comparer);

    /// <summary>Los que esperan a su origen, o a saber si sigue ahí.</summary>
    public IEnumerable<TransferId> Held => _watches.Values.SelectMany(w => w.Held).Select(f => f.Transfer.Id);

    public IEnumerable<string> Away => _watches.Where(w => w.Value.Down).Select(w => w.Key);

    public void Reads(TransferId id, string volume)
    {
        _volumes[id] = volume;
        _open[volume] = _open.GetValueOrDefault(volume) + 1;
    }

    /// <summary>Algo falló: antes de nada, ¿está su origen? False si no se sabe de dónde se lee.</summary>
    public bool Check(AttemptFailed fact, Turn turn)
    {
        if (!_volumes.TryGetValue(fact.Transfer.Id, out var volume))
        {
            return false;
        }

        if (!_watches.TryGetValue(volume, out var watch))
        {
            _watches[volume] = watch = new SourceWatch();
        }

        watch.Held.Add(fact);
        if (watch.Down)
        {
            turn.Publish(new WaitingForSource(fact.Transfer));
        }
        else
        {
            Probe(volume, watch, turn);
        }

        return true;
    }

    /// <summary>Quien recorre lo tirado ya vio que no está: se mira hasta que vuelva, o hasta que no haga falta.</summary>
    public void Want(string volume, bool wanted, Turn turn)
    {
        if (!wanted)
        {
            if (_wanted.Remove(volume) && !_open.ContainsKey(volume))
            {
                Forget(volume, turn);
            }

            return;
        }
        _wanted.Add(volume);
        if (!_watches.TryGetValue(volume, out var watch))
        {
            _watches[volume] = watch = new SourceWatch();
        }

        if (watch.Down)
        {
            return;
        }

        GoesAway(volume, watch, turn);
        if (!watch.Probing)
        {
            LookLater(volume, turn);
        }
    }

    public void ProbeAgain(string volume, Turn turn)
    {
        if (_watches.TryGetValue(volume, out var watch))
        {
            Probe(volume, watch, turn);
        }
    }

    private static void Probe(string volume, SourceWatch watch, Turn turn)
    {
        if (watch.Probing)
        {
            return;
        }

        watch.Probing = true;
        turn.Run(new ProbeSource(volume));
    }

    /// <summary>
    /// Lo que dijo la sonda. No está: esperan, y se vuelve a mirar dentro de un rato, las veces que haga falta. Volvió: siguen. Se devuelven los
    /// que no esperan: los de uno que estaba (el fallo no era suyo, hay que mirar el destino) y los de uno al que no se espera.
    /// </summary>
    public IReadOnlyList<AttemptFailed> Probed(SourceProbed probed, Turn turn)
    {
        if (!_watches.TryGetValue(probed.Volume, out var watch))
        {
            return [];
        }

        watch.Probing = false;
        if (probed.Responds)
        {
            _watches.Remove(probed.Volume);
            _wanted.Remove(probed.Volume);
            if (!watch.Down)
            {
                return watch.Held;
            }

            turn.Publish(new SourceAway(probed.Volume, IsAway: false));
            foreach (var fact in watch.Held)
            {
                turn.Publish(new RetryReady(fact.Transfer.Id));
            }

            return [];
        }
        if (!probed.ComesBack)
        {
            _watches.Remove(probed.Volume);
            _wanted.Remove(probed.Volume);
            if (watch.Down)
            {
                turn.Publish(new SourceAway(probed.Volume, IsAway: false));   // se le esperaba, y ya no: nadie más lo espera
            }

            return watch.Held;
        }

        if (!watch.Down)
        {
            GoesAway(probed.Volume, watch, turn);
        }

        LookLater(probed.Volume, turn);
        return [];
    }

    private static void GoesAway(string volume, SourceWatch watch, Turn turn)
    {
        watch.Down = true;
        turn.Publish(new SourceAway(volume, IsAway: true));
        foreach (var fact in watch.Held)
        {
            turn.Publish(new WaitingForSource(fact.Transfer));
        }
    }

    private void LookLater(string volume, Turn turn) => turn.After(probeEvery, new ProbeSourceDue(volume), new ProbeKey(volume));

    /// <summary>Terminó, o se lee ya de otro sitio. Contesta si esperaba a su origen.</summary>
    public bool Leave(TransferId id, Turn turn)
    {
        if (!_volumes.Remove(id, out var volume))
        {
            return false;
        }

        var left = _open[volume] - 1;
        if (left > 0)
        {
            _open[volume] = left;
        }
        else
        {
            _open.Remove(volume);
        }

        if (!_watches.TryGetValue(volume, out var watch))
        {
            return false;
        }

        var waited = watch.Held.RemoveAll(f => f.Transfer.Id == id) > 0;
        if (left <= 0 && !_wanted.Contains(volume))
        {
            Forget(volume, turn);
        }

        return waited;
    }

    /// <summary>Ya nadie quiere nada de él: se deja de mirar. Lo que se tire después lo intentará de nuevas.</summary>
    private void Forget(string volume, Turn turn)
    {
        if (!_watches.Remove(volume, out var watch))
        {
            return;
        }

        turn.CancelTimer(new ProbeKey(volume));
        if (watch.Down)
        {
            turn.Publish(new SourceAway(volume, IsAway: false, Forgotten: true));
        }
    }

    /// <summary>La clave de la próxima sonda de un origen que no está.</summary>
    private readonly record struct ProbeKey(string Volume);
}
