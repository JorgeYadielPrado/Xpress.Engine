using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Dispatch;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Progress;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Readers;

/// <summary>
/// Cómo se lee cada disco de origen: en pausa, cuántos ficheros a la vez y qué otros discos le
/// ayudan con otra copia de lo mismo. Solo lleva lo que se pidió; qué se lee y cuándo lo decide el reparto, que
/// reacciona a <see cref="ReaderChanged"/> y <see cref="HelperHas"/>.
/// </summary>
internal sealed class ReadersFeature(TimeSpan? pauseLimit = null)
{
    /// <summary>Lecturas seguidas que falla un ayudante antes de dejarlo: seguramente ya no está.</summary>
    internal const int FailuresAllowed = 3;

    private readonly Dictionary<string, ReaderSettings> _readers = new(Paths.Comparer);
    private TimeSpan? _pauseLimit = pauseLimit;

    public void Register(Routes routes)
    {
        routes.Command<PauseReader>((c, turn) => Change(c.Volume, r => r.Paused = c.Paused, turn));
        routes.Command<ReaderPauseDue>((c, turn) =>
        {
            if (_readers.GetValueOrDefault(c.Volume) is not { Paused: true })
            {
                return;
            }

            Change(c.Volume, r => r.Paused = false, turn);
            turn.Publish(new PauseRanOut(null, c.Volume));
        });
        routes.Fact<PauseLimitChanged>((f, turn) =>
        {
            _pauseLimit = f.Limit;
            foreach (var (volume, reader) in _readers)
            {
                if (reader.Paused)
                {
                    Count(volume, turn);
                }
            }
        });
        routes.Command<SetParallel>((c, turn) => Change(c.Volume, r => r.Parallel = c.Parallel, turn));
        routes.Request<AddHelper, bool>((r, turn) =>
        {
            if (Of(r.Volume).Find(r.Disk) is not null)
            {
                return false;
            }

            Change(r.Volume, s => s.Helpers.Add(new Helper(r.Disk, r.Folders)), turn);
            turn.Publish(new HelperHas(r.Volume, r.Disk, r.Files));
            return true;
        });
        routes.Request<RemoveHelper, bool>((r, turn) => Drop(r.Volume, r.Disk, turn));
        routes.Request<CollectReads, ReadsDraft>((r, turn) =>
        {
            var draft = new ReadsDraft(r.Volume);
            turn.Publish(new CollectingReads(draft));
            return draft;
        });
        // Lo que llega después de añadir un ayudante también puede tenerlo.
        routes.Fact<TransfersQueued>((f, turn) =>
        {
            foreach (var group in f.Transfers.GroupBy(q => q.Volume, Paths.Comparer))
            {
                Look(group.Key, group.Select(q => new WantedFile(q.Transfer.SourcePath, q.Transfer.Length, q.LastWriteUtc)), turn);
            }
        });
        routes.Command<HelperLooked>((c, turn) =>
        {
            if (_readers.GetValueOrDefault(c.Volume)?.Find(c.Disk) is not null)
            {
                turn.Publish(new HelperHas(c.Volume, c.Disk, c.Files));
            }
        });
        routes.Fact<HelpedReadDone>((f, turn) =>
        {
            if (_readers.GetValueOrDefault(f.Volume)?.Find(f.Disk) is not { } helper)
            {
                return;
            }

            helper.Failures = f.Worked ? 0 : helper.Failures + 1;
            if (helper.Failures < FailuresAllowed)
            {
                return;
            }

            Drop(f.Volume, f.Disk, turn);
            turn.Publish(new HelperGaveUp(f.Volume, f.Disk));
        });
        routes.Fact<SourceSwitched>(OnSwitched);
        routes.Fact<PhotoTaken>((f, _) =>
        {
            foreach (var (volume, settings) in _readers)
            {
                var photo = f.Draft.Reader(volume);
                (photo.IsPaused, photo.Parallel) = (settings.Paused, settings.Parallel);
                photo.Helpers = [.. settings.Helpers.Select(h => new ReaderHelper(h.Disk, h.Folders.To))];
            }
        });
    }

    /// <summary>
    /// Es la misma lectura, de otro disco: sus ajustes van con ella, y quien le ayudaba le sigue ayudando. Siempre
    /// avisa de cómo queda el nuevo: el reparto espera a eso para leer de él.
    /// </summary>
    private void OnSwitched(SourceSwitched switched, Turn turn)
    {
        var before = _readers.GetValueOrDefault(switched.From) ?? new ReaderSettings();
        List<Helper> helpers = [.. before.Helpers];
        var (paused, parallel) = (before.Paused, before.Parallel);
        Change(switched.From, r =>
        {
            (r.Paused, r.Parallel) = (false, 1);
            r.Helpers.Clear();
        }, turn);
        _readers.Remove(switched.From);
        Change(switched.To, r =>
        {
            r.Paused |= paused;
            r.Parallel = Math.Max(r.Parallel, parallel);
            foreach (var helper in helpers)
            {
                if (!Paths.Comparer.Equals(helper.Disk, switched.To) && r.Find(helper.Disk) is null && MatchRules.Follow(helper.Folders, switched.Folders) is { } pair)
                {
                    r.Helpers.Add(new Helper(helper.Disk, pair));
                }
            }
        }, turn);
        Look(switched.To, switched.Open.Select(s => new WantedFile(s.Transfer.SourcePath, s.Transfer.Length, s.LastWriteUtc)), turn);
    }

    private ReaderSettings Of(string volume)
    {
        if (!_readers.TryGetValue(volume, out var reader))
        {
            _readers[volume] = reader = new ReaderSettings();
        }

        return reader;
    }

    private void Change(string volume, Action<ReaderSettings> change, Turn turn)
    {
        var reader = Of(volume);
        var paused = reader.Paused;
        change(reader);
        if (reader.Paused && !paused)
        {
            Count(volume, turn);
        }
        else if (paused && !reader.Paused)
        {
            turn.CancelTimer(new PauseClock(volume));
        }

        turn.Publish(new ReaderChanged(volume, reader.Paused, reader.Parallel, [.. reader.Helpers.Select(h => h.Disk)]));
    }

    /// <summary>Empieza a contar su pausa, si tiene límite.</summary>
    private void Count(string volume, Turn turn)
    {
        if (_pauseLimit is { } limit)
        {
            turn.After(limit, new ReaderPauseDue(volume), new PauseClock(volume));
        }
        else
        {
            turn.CancelTimer(new PauseClock(volume));
        }
    }

    /// <summary>La clave del reloj de su pausa en el temporizador central.</summary>
    private readonly record struct PauseClock(string Volume);

    private bool Drop(string volume, string disk, Turn turn)
    {
        if (_readers.GetValueOrDefault(volume)?.Find(disk) is not { } helper)
        {
            return false;
        }

        Change(volume, r => r.Helpers.Remove(helper), turn);
        return true;
    }

    private void Look(string volume, IEnumerable<WantedFile> files, Turn turn)
    {
        if (_readers.GetValueOrDefault(volume) is not { Helpers.Count: > 0 } reader)
        {
            return;
        }

        List<WantedFile> wanted = [.. files.DistinctBy(f => f.Path, Paths.Comparer)];
        foreach (var helper in reader.Helpers)
        {
            turn.Run(new LookInHelper(volume, helper.Disk, helper.Folders, wanted));
        }
    }
}
