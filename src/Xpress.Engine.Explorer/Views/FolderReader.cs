using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Mira: lo que hay en una carpeta y lo que se encuentra en ella, con lo que se está copiando encima. No cambia nada.</summary>
internal sealed class FolderReader(DeviceTable devices, CopyView copies)
{
    private const int MaxResults = 5_000;

    public async Task<Listing> ListAsync(string folder, ViewOptions options)
    {
        folder = FilePath.Full(folder);
        var device = devices.Of(folder);
        // Primero lo que se copia: lo que acabe mientras se lee aún sale como que llega, y nunca falta.
        var coming = await copies.InAsync(folder).ConfigureAwait(false);
        var (here, items, space) = await device.Calls.AskAsync(() => (device.Files.IsHere(), device.Files.List(folder), device.Files.Space())).ConfigureAwait(false);
        if (!here) throw NotConnected();
        if (items is null && !coming.IsComing) throw new DirectoryNotFoundException(Texts.Format(TextKey.FolderGone, folder));
        return new Listing(folder, ListingRules.Merge(folder, items ?? [], coming, options), space);
    }

    public async Task<Found> SearchAsync(string query, string folder, int limit, bool hidden, CancellationToken cancel)
    {
        var words = NameRules.Words(query);
        if (words.Count == 0) throw new ArgumentException(Texts.Format(TextKey.SearchMissing), nameof(query));
        folder = FilePath.Full(folder);
        limit = Math.Clamp(limit, 1, MaxResults);
        var device = devices.Of(folder);
        if (!await device.Calls.AskAsync(device.Files.IsHere).ConfigureAwait(false)) throw NotConnected();
        var coming = await copies.UnderAsync(folder).ConfigureAwait(false);
        return await Task.Run(Search, cancel).WaitAsync(cancel).ConfigureAwait(false);

        Found Search()
        {
            List<Entry> found = [];
            var truncated = false;
            foreach (var entry in ListingRules.Files(Walk(), coming, hidden).Where(e => NameRules.Matches(e.Name, words)))
            {
                truncated = found.Count == limit;
                if (truncated) break;
                found.Add(entry);
            }
            return new Found([.. found.OrderBy(e => e.Path, NaturalOrder.Instance)], truncated);
        }

        IEnumerable<Item> Walk()
        {
            foreach (var item in device.Files.Walk(folder))
            {
                cancel.ThrowIfCancellationRequested();
                yield return item;
            }
        }
    }

    private static InvalidOperationException NotConnected() => new(Texts.Format(TextKey.NotConnected));
}
