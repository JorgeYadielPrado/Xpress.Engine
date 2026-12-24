using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>
/// Compara dos carpetas, de discos distintos o del mismo. Mira siempre los discos, no lo que se recuerda: de aquí sale lo que se copia y se borra.
/// Donde no se puede mirar en un lado, no se da nada por perdido en el otro.
/// </summary>
internal sealed class FolderComparer(DeviceTable devices)
{
    public async Task<Comparison> CompareAsync(string left, string right, CompareOptions options, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        (left, right) = (FilePath.Full(left), FilePath.Full(right));
        if (FilePath.IsIn(left, right) || FilePath.IsIn(right, left))
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.InsideItself, FilePath.Name(right));
        }
        // Donde no se guarda la fecha, la que dice no significa nada.
        if (!devices.Of(left).Traits.KeepsDate || !devices.Of(right).Traits.KeepsDate)
        {
            options = options with { IgnoreDates = true };
        }

        List<Difference> all = [];
        List<(int Index, Item Left, Item Right)> toRead = [];
        var open = new Queue<string>([""]);
        while (open.TryDequeue(out var folder))
        {
            cancel.ThrowIfCancellationRequested();
            var sides = await Task.WhenAll(ListAsync(left, folder, options), ListAsync(right, folder, options)).ConfigureAwait(false);
            if (sides[0] is not { } ones || sides[1] is not { } others)
            {
                var at = all.FindIndex(d => d.Path == folder);   // la carpeta ya salió: era igual en los dos
                all[at] = all[at] with { Kind = DifferenceKind.Unread };
                continue;
            }
            foreach (var name in ones.Keys.Union(others.Keys, Paths.Comparer).Order(NaturalOrder.Instance))
            {
                var path = FilePath.Join(folder, name);
                Item? one = ones.TryGetValue(name, out var l) ? l : null, other = others.TryGetValue(name, out var r) ? r : null;
                var kind = one is null ? DifferenceKind.OnlyRight : other is null ? DifferenceKind.OnlyLeft : SyncRules.Kind(l, r, options);
                if (options.Contents && one is { IsFolder: false } && other is { IsFolder: false } && l.Length == r.Length)
                {
                    toRead.Add((all.Count, l, r));
                }

                if (options.Deep && one is { IsFolder: true, IsLink: false } && other is { IsFolder: true, IsLink: false })
                {
                    open.Enqueue(path);
                }

                all.Add(new Difference(path, kind, ToEntry(one), ToEntry(other)));
            }
            progress?.Report(new OperationProgress(0, all.Count, 0, 0));
        }
        await ReadAsync(all, toRead, options, progress, cancel).ConfigureAwait(false);
        return new Comparison(left, right, [.. all.OrderBy(d => d.Path, NaturalOrder.Instance)]);
    }

    /// <summary>Los que ocupan lo mismo, byte a byte: manda lo que tienen dentro, no la fecha.</summary>
    private async Task ReadAsync(List<Difference> all, List<(int Index, Item Left, Item Right)> pairs, CompareOptions options, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        var reader = new ContentReader();
        var (files, bytes, total) = (0, 0L, pairs.Sum(p => p.Left.Length));
        foreach (var (index, left, right) in pairs)
        {
            var before = bytes;
            try
            {
                var same = await reader.AreSameAsync(devices.Of(left.Path), left.Path, devices.Of(right.Path), right.Path, count =>
                {
                    bytes += count;
                    progress?.Report(new OperationProgress(files, pairs.Count, bytes, total));
                }, cancel).ConfigureAwait(false);
                var kind = same ? DifferenceKind.Same : SyncRules.Kind(left, right, options) is var byDate and not DifferenceKind.Same ? byDate : DifferenceKind.Different;
                all[index] = all[index] with { Kind = kind };
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException and not NoAnswerException) { all[index] = all[index] with { Kind = DifferenceKind.Unread }; }
            (files, bytes) = (files + 1, before + left.Length);
            progress?.Report(new OperationProgress(files, pairs.Count, bytes, total));
        }
    }

    /// <summary>Lo que hay en un lado, por nombre. Null si no se puede mirar; la primera, si no se puede, lanza.</summary>
    private async Task<Dictionary<string, Item>?> ListAsync(string root, string folder, CompareOptions options)
    {
        var path = folder.Length == 0 ? root : FilePath.Join(root, folder);
        var device = devices.Of(path);
        try
        {
            if (await device.ListAsync(path).ConfigureAwait(false) is { } items)
            {
                var byName = new Dictionary<string, Item>(Paths.Comparer);
                foreach (var item in items.Where(i => (options.Hidden || !i.IsHidden) && !Paths.IsEngineFile(i.Path)))
                {
                    byName[Paths.Fold(FilePath.Name(item.Path))] = item;
                }

                return byName;
            }
            // Estaba en la de arriba y ya no: puede que se haya ido el disco entero. No es que esté vacía.
            return folder.Length > 0 ? null : throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.FolderGone, path);
        }
        catch (Exception e) when (folder.Length > 0 && e is UnauthorizedAccessException or IOException and not NoAnswerException and not DirectoryNotFoundException) { return null; }
    }

    private static Entry? ToEntry(Item? item) => item is { } i ? new Entry(i.Path, i.IsFolder, i.Length, i.LastWriteUtc, i.IsHidden) : null;
}
