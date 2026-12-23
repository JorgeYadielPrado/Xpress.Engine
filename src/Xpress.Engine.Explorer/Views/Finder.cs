using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Recorre una carpeta entera para contestar algo: qué tiene ese nombre, o cuánto ocupa. En modo virtual, solo lo que se sabe.</summary>
internal sealed class Finder(DeviceTable devices, CopyView copies, CopyWatch watch, Walker walker)
{
    private const int MostFound = 5_000;

    public async Task<Found> SearchAsync(string query, string folder, SearchOptions options, CancellationToken cancel)
    {
        var words = NameRules.Words(query);
        if (words.Count == 0) throw new ArgumentException(Texts.Format(TextKey.SearchMissing), nameof(query));
        folder = FilePath.Full(folder);
        var limit = Math.Clamp(options.Limit, 1, MostFound);
        var device = await ReadyAsync(folder).ConfigureAwait(false);
        var coming = await copies.UnderAsync(folder).ConfigureAwait(false);
        await watch.CatchUpAsync().ConfigureAwait(false);
        var hides = device.View.HideSkipped && !options.Skipped && !device.IsSkipped(folder);
        List<Item> found = [];
        var unread = 0;
        // Los parciales de lo que se copia salen con el nombre de su fichero: de más, para no quedarse corto al quitarlos.
        var enough = limit + 1 + coming.Count(c => c.IsLive);
        await foreach (var walked in walker.WalkAsync(device, folder, new Walk(Source(device), Enters), cancel).ConfigureAwait(false))
        {
            if (walked.Items is null) unread++;
            else found.AddRange(walked.Items.Where(i => Shows(i) && NameRules.Matches(Path.GetFileName(i.Path), words)));
            if (found.Count >= enough) break;
        }
        List<Entry> entries = [.. ListingRules.Files(found, coming, options.Hidden, device.View.FromMemory).Where(e => NameRules.Matches(e.Name, words)).Take(limit + 1)];
        return new Found([.. entries.Take(limit).OrderBy(e => e.Path, NaturalOrder.Instance)], entries.Count > limit, unread);

        bool Shows(Item item) => options.Hidden || !item.IsHidden;

        bool Enters(Item item) => Shows(item) && !(hides && device.IsSkipped(item.Path));
    }

    /// <param name="paths">Cosas de cualquier disco, sin repetir y sin lo que ya va dentro de otra.</param>
    /// <param name="progress">Cómo va la cuenta, carpeta a carpeta.</param>
    public async Task<Measured> MeasureAsync(IReadOnlyList<string> paths, IProgress<Measured>? progress, CancellationToken cancel)
    {
        await watch.CatchUpAsync().ConfigureAwait(false);
        var sum = new Measured(0, 0, 0, 0);
        foreach (var path in paths)
        {
            var device = await ReadyAsync(path).ConfigureAwait(false);
            // La raíz de un disco no está dentro de nada: es una carpeta.
            var item = Paths.Comparer.Equals(path, device.Root) ? new Item(path, true, 0, default, false) : await device.LookAsync(path).ConfigureAwait(false);
            if (item is not { } asked) throw new FileNotFoundException(Texts.Format(TextKey.FileGone, path));
            if (asked is { IsFolder: false } or { IsLink: true })
            {
                sum = sum with { Files = sum.Files + 1, Bytes = sum.Bytes + asked.Length };
                continue;
            }
            await foreach (var walked in walker.WalkAsync(device, path, new Walk(Source(device), _ => true), cancel).ConfigureAwait(false))
            {
                var files = (walked.Items ?? []).Where(i => i is { IsFolder: false } or { IsLink: true }).ToList();
                sum = new Measured(sum.Files + files.Count, sum.Folders + 1, sum.Bytes + files.Sum(f => f.Length), sum.Unread + (walked.Items is null ? 1 : 0));
                progress?.Report(sum);
            }
        }
        return sum;
    }

    private static Func<string, Task<IReadOnlyList<Item>?>> Source(Device device) => device.View.FromMemory ? folder => Task.FromResult(device.Memory.Find(folder)) : device.ListAsync;

    private async Task<Device> ReadyAsync(string path)
    {
        var device = devices.Of(path);
        return device.View.FromMemory || await device.IsHereAsync().ConfigureAwait(false) ? device : throw new InvalidOperationException(Texts.Format(TextKey.NotConnected));
    }
}
