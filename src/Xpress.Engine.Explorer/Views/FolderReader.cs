using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Views;

/// <summary>Mira lo que hay en una carpeta, con lo que se está copiando encima. No cambia nada.</summary>
internal sealed class FolderReader(DeviceTable devices, CopyView copies, CopyWatch watch, AheadReader ahead)
{
    public async Task<Listing> ListAsync(string folder, ViewOptions options)
    {
        folder = FilePath.Full(folder);
        var device = devices.Of(folder);
        // Primero lo que se copia: lo que acabe mientras se lee aún sale como que llega, y nunca falta.
        var coming = await copies.InAsync(folder).ConfigureAwait(false);
        await watch.CatchUpAsync().ConfigureAwait(false);
        var opened = await device.OpenAsync(folder).ConfigureAwait(false);
        if (!opened.IsHere)
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.NotConnected);
        }

        if (opened.Items is null && !coming.IsComing)
        {
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.FolderGone, folder);
        }

        ahead.Opened(device, folder, opened.Items ?? []);
        return ToListing(device, folder, opened, coming, options);
    }

    /// <summary>Lo que se sabe de una carpeta, sin mirar el disco. Null si nada.</summary>
    public async Task<Listing?> RememberedAsync(string folder, ViewOptions options)
    {
        folder = FilePath.Full(folder);
        var device = devices.Of(folder);
        var coming = await copies.InAsync(folder).ConfigureAwait(false);
        await watch.CatchUpAsync().ConfigureAwait(false);
        return device.Remembered(folder) is { } known ? ToListing(device, folder, known, coming, options) : null;
    }

    /// <summary>Una sola cosa, como sale en su carpeta. Null si no está ni va a llegar.</summary>
    public async Task<Entry?> LookAsync(string path)
    {
        path = FilePath.Full(path);
        var device = devices.Of(path);
        if (Above(path) is not { } folder)
        {
            return new Entry(path, true, 0, null);
        }

        var coming = await copies.InAsync(folder).ConfigureAwait(false);
        await watch.CatchUpAsync().ConfigureAwait(false);
        IReadOnlyList<Item> items = await device.LookAsync(path).ConfigureAwait(false) is { } item ? [item] : [];
        var opened = new Opened(IsHere: true, items, null, device.View.FromMemory);
        return ToListing(device, folder, opened, coming, new ViewOptions { Hidden = true, Skipped = true }).Entries.FirstOrDefault(e => Paths.Comparer.Equals(e.Path, path));
    }

    /// <summary>La carpeta que lo contiene. Null si no hay más arriba.</summary>
    public string? Above(string path) => devices.Above(path);

    private static Listing ToListing(Device device, string folder, Opened opened, CopiesIn coming, ViewOptions options)
    {
        var entries = ListingRules.Merge(folder, opened.Items ?? [], coming, options, opened.FromMemory).Select(e => Known(device, e)).ToList();
        entries = [.. ListingRules.Edited(folder, entries, device.Edits.All)];
        // Dentro de una que se salta se entró a propósito: ahí se ve todo. Y nunca se esconde lo que se está copiando.
        var hides = device.View.HideSkipped && !options.Skipped && !device.IsSkipped(folder);
        var hidden = hides ? entries.RemoveAll(e => e is { IsSkipped: true, Pending: 0 }) : 0;
        return new Listing(folder, ListingRules.Sort(entries, options), opened.Space, hidden, opened.FromMemory, device.LooksDamaged);
    }

    private static Entry Known(Device device, Entry entry)
    {
        if (!entry.IsFolder)
        {
            return entry;
        }

        var (items, size) = device.Memory.SizeOf(entry.Path);
        return entry with { Items = items, Size = size, IsSkipped = device.IsSkipped(entry.Path) };
    }
}
