using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Dispatch;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy.Features.Progress;

/// <summary>
/// Lo que se ve avanzar de cada lector: lo leído en la sesión, su velocidad y el fichero en que va. Nadie depende de ella.
/// </summary>
internal sealed class ReadingFeature(ReadMeter meter)
{
    private static readonly TimeSpan _gap = TimeSpan.FromSeconds(1);

    /// <summary>Lo leído de un disco para un lector: el suyo, o uno que le ayuda.</summary>
    private sealed class DiskTotals
    {
        public int Files { get; set; }
        public long Ended { get; set; }
        public DateTimeOffset LastRead { get; set; }
        public TargetSpeed Speed { get; } = new();
    }

    private sealed class ReadingOfVolume
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string? Previous { get; set; }
        public Dictionary<string, DiskTotals> Disks { get; } = new(Paths.Comparer);

        public DiskTotals Of(string disk)
        {
            if (!Disks.TryGetValue(disk, out var totals))
            {
                Disks[disk] = totals = new DiskTotals();
            }

            return totals;
        }
    }

    private readonly Dictionary<string, ReadingOfVolume> _readers = new(Paths.Comparer);
    private readonly Dictionary<long, ReadBegan> _reads = [];

    public void Register(Routes routes)
    {
        routes.Fact<ReadBegan>((f, turn) =>
        {
            Pass(turn);
            _reads[f.Read] = f;
            Of(f.Volume).Of(f.Disk);
        });
        routes.Fact<ReadEnded>((f, turn) =>
        {
            Pass(turn);
            if (!_reads.Remove(f.Read, out var read))
            {
                return;
            }

            var disk = Of(read.Volume).Of(read.Disk);
            disk.Ended += meter.Take(f.Read);
            if (f.Worked)
            {
                disk.Files++;
            }
        });
        // Es la misma lectura, de otro disco: conserva quién es y lo que llevaba.
        routes.Fact<SourceSwitched>((f, _) =>
        {
            if (!_readers.Remove(f.From, out var reader))
            {
                return;
            }

            reader.Previous = f.From;
            if (reader.Disks.Remove(f.From, out var own))
            {
                reader.Disks[f.To] = own;
            }

            _readers[f.To] = reader;
            foreach (var (id, read) in _reads.Where(r => Paths.Comparer.Equals(r.Value.Volume, f.From)).ToList())
            {
                _reads[id] = read with { Volume = f.To, Disk = Paths.Comparer.Equals(read.Disk, f.From) ? f.To : read.Disk };
            }
        });
        routes.Fact<SpeedSampled>((_, turn) => Pass(turn));
        routes.Fact<PhotoTaken>((f, turn) =>
        {
            Pass(turn);
            foreach (var (volume, reader) in _readers)
            {
                var photo = f.Draft.Reader(volume);
                (photo.Id, photo.Previous) = (reader.Id, reader.Previous);
                photo.Totals = reader.Disks.ToDictionary(d => d.Key, d => new ReadTotals(d.Value.Files, Bytes(volume, d.Key, d.Value), d.Value.Speed.Current), Paths.Comparer);
            }
            foreach (var read in _reads.Values)
            {
                var (bytes, waits) = meter.Now(read.Read);
                f.Draft.Reader(read.Volume).Reading.Add(new ReadingFile(read.Disk, read.Path, read.From + bytes, read.Length, read.Targets, waits));
            }
        });
    }

    private ReadingOfVolume Of(string volume)
    {
        if (!_readers.TryGetValue(volume, out var reader))
        {
            _readers[volume] = reader = new ReadingOfVolume();
        }

        return reader;
    }

    private IEnumerable<ReadBegan> Going(string volume, string disk) =>
        _reads.Values.Where(r => Paths.Comparer.Equals(r.Volume, volume) && Paths.Comparer.Equals(r.Disk, disk));

    private long Bytes(string volume, string disk, DiskTotals totals) => totals.Ended + Going(volume, disk).Sum(r => meter.Now(r.Read).Bytes);

    /// <summary>El rato hasta ahora cuenta como lo que era.</summary>
    private void Pass(Turn turn)
    {
        foreach (var (volume, reader) in _readers)
        {
            foreach (var (disk, totals) in reader.Disks)
            {
                if (Going(volume, disk).Any())
                {
                    totals.LastRead = turn.Now;
                }

                var reading = turn.Now - totals.LastRead < _gap;   // entre un fichero y el siguiente sigue leyendo
                totals.Speed.Pass(turn.Now, Bytes(volume, disk, totals), reading, reading);
            }
        }
    }
}
