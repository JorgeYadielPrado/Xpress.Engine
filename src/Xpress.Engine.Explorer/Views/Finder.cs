using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Recorre una carpeta entera para contestar algo: qué tiene ese nombre, o cuánto ocupa. En modo virtual, solo lo que se sabe.</summary>
internal sealed class Finder(DeviceTable devices, CopyView copies, CopyWatch watch, Walker walker)
{
    private const int _mostFound = 5_000;
    private const int _mostFlat = 100_000;

    public async Task<Found> SearchAsync(string query, string folder, SearchOptions options, CancellationToken cancel)
    {
        var filter = new NameFilter(query);
        if (filter.IsEmpty)
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.SearchMissing);
        }

        var found = await CollectAsync(FilePath.Full(folder), filter, onlyFiles: false, options with { Limit = Math.Clamp(options.Limit, 1, _mostFound) }, cancel).ConfigureAwait(false);
        return found with { Entries = [.. found.Entries.OrderBy(e => e.Path, NaturalOrder.Instance)] };
    }

    /// <summary>Todos los ficheros de una carpeta y las de dentro, en una sola lista.</summary>
    public async Task<Found> FlattenAsync(string folder, ViewOptions options, CancellationToken cancel)
    {
        var search = new SearchOptions { Limit = _mostFlat, Hidden = options.Hidden, Skipped = options.Skipped };
        var found = await CollectAsync(FilePath.Full(folder), new NameFilter(options.Filter), onlyFiles: true, search, cancel).ConfigureAwait(false);
        return found with { Entries = ListingRules.Sort(found.Entries, options) };
    }

    private async Task<Found> CollectAsync(string folder, NameFilter filter, bool onlyFiles, SearchOptions options, CancellationToken cancel)
    {
        var device = await ReadyAsync(folder).ConfigureAwait(false);
        var coming = await copies.UnderAsync(folder).ConfigureAwait(false);
        await watch.CatchUpAsync().ConfigureAwait(false);
        var hides = device.View.HideSkipped && !options.Skipped && !device.IsSkipped(folder);
        List<Item> found = [];
        var unread = 0;
        // Los parciales de lo que se copia salen con el nombre de su fichero: de más, para no quedarse corto al quitarlos.
        var enough = options.Limit + 1 + coming.Count(c => c.IsLive);
        await foreach (var walked in walker.WalkAsync(device, folder, new Walk(device.ScanAsync, Enters), cancel).ConfigureAwait(false))
        {
            if (walked.Items is null)
            {
                unread++;
            }
            else
            {
                found.AddRange(walked.Items.Where(i => Shows(i) && !(onlyFiles && i.IsFolder) && filter.Matches(FilePath.Name(i.Path))));
            }

            if (found.Count >= enough)
            {
                break;
            }
        }
        List<Entry> entries = [.. ListingRules.Files(found, coming, options.Hidden, device.View.FromMemory).Where(e => filter.Matches(e.Name)).Take(options.Limit + 1)];
        return new Found([.. entries.Take(options.Limit)], entries.Count > options.Limit, unread);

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
            if (item is not { } asked)
            {
                throw Texts.Error(m => new FileNotFoundException(m), TextKey.FileGone, path);
            }

            if (asked is { IsFolder: false } or { IsLink: true })
            {
                sum = sum with { Files = sum.Files + 1, Bytes = sum.Bytes + asked.Length };
                continue;
            }
            await foreach (var walked in walker.WalkAsync(device, path, new Walk(device.ScanAsync, _ => true), cancel).ConfigureAwait(false))
            {
                var files = (walked.Items ?? []).Where(i => i is { IsFolder: false } or { IsLink: true }).ToList();
                sum = new Measured(sum.Files + files.Count, sum.Folders + 1, sum.Bytes + files.Sum(f => f.Length), sum.Unread + (walked.Items is null ? 1 : 0));
                progress?.Report(sum);
            }
        }
        return sum;
    }

    private async Task<Device> ReadyAsync(string path)
    {
        var device = devices.Of(path);
        return device.View.FromMemory || await device.IsHereAsync().ConfigureAwait(false) ? device : throw Texts.Error(m => new InvalidOperationException(m), TextKey.NotConnected);
    }
}
