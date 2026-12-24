using System.Diagnostics;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>En qué discos se está copiando. Se mira de vez en cuando, no por cada pregunta: son miles.</summary>
internal sealed class DiskTraffic(CopyEngine engine) : IDiskTraffic
{
    private static readonly TimeSpan _fresh = TimeSpan.FromMilliseconds(250);

    /// <summary>Lo que se espera como mucho con el disco ocupado.</summary>
    private static readonly TimeSpan _longest = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private Seen _seen = new(null, [], []);

    /// <param name="At">Cuándo se miró.</param>
    /// <param name="Mounts">Dónde está montado cada disco.</param>
    /// <param name="Busy">Los que están leyendo o escribiendo.</param>
    private sealed record Seen(long? At, string[] Mounts, HashSet<string> Busy)
    {
        public bool IsBusy(string path) => Busy.Count > 0 && Busy.Contains(DiskOf(path, Mounts));
    }

    public async Task WaitQuietAsync(string path, CancellationToken cancel)
    {
        var start = Stopwatch.GetTimestamp();
        while ((await LookAsync(cancel)).IsBusy(path) && Stopwatch.GetElapsedTime(start) < _longest)
        {
            await Task.Delay(_fresh, cancel);
        }
    }

    private async Task<Seen> LookAsync(CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel);
        try
        {
            if (_seen.At is { } at && Stopwatch.GetElapsedTime(at) < _fresh)
            {
                return _seen;
            }

            var now = await engine.SnapshotAsync();
            var mounts = DriveInfo.GetDrives().Select(d => d.Name).ToArray();
            var working = now.Targets.Where(t => t.Running.Count > 0).Select(t => t.Root).Concat(now.Readers.SelectMany(r => r.Reading).Select(f => f.Path));
            return _seen = new Seen(Stopwatch.GetTimestamp(), mounts, [.. working.Select(path => DiskOf(path, mounts))]);
        }
        finally { _turn.Release(); }
    }

    /// <summary>El disco montado más adentro de esa ruta.</summary>
    private static string DiskOf(string path, string[] mounts) =>
        mounts.Where(m => path.StartsWith(m, StringComparison.OrdinalIgnoreCase)).MaxBy(m => m.Length) ?? path;
}
