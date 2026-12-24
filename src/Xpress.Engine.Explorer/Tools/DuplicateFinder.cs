using System.Security.Cryptography;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>
/// Busca ficheros con lo mismo dentro, se llamen como se llamen. Solo lee los que ocupan igual que otro, y enteros solo si empiezan igual: dos que salen
/// juntos son iguales de verdad.
/// </summary>
internal sealed class DuplicateFinder(DeviceTable devices, Walker walker)
{
    private const int _head = 64 * 1024;

    private sealed class Search(DeviceTable devices, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        private readonly ContentReader _reader = new();
        private int _files, _total;
        private long _bytes, _totalBytes;

        public List<ChangeFailure> Unread { get; } = [];

        /// <summary>Junta los que tienen lo mismo; los que se quedan solos no salen.</summary>
        public async Task<List<List<Item>>> SplitAsync(IReadOnlyList<List<Item>> groups, int? upTo)
        {
            (_files, _bytes) = (0, 0);
            (_total, _totalBytes) = (groups.Sum(g => g.Count), groups.Sum(g => g.Sum(i => Math.Min(i.Length, upTo ?? long.MaxValue))));
            List<List<Item>> same = [];
            foreach (var group in groups)
            {
                var byHash = new Dictionary<string, List<Item>>();
                foreach (var item in group)
                {
                    if (await HashAsync(item, upTo).ConfigureAwait(false) is not { } hash)
                    {
                        continue;
                    }

                    if (!byHash.TryGetValue(hash, out var together))
                    {
                        byHash[hash] = together = [];
                    }

                    together.Add(item);
                }
                same.AddRange(byHash.Values.Where(g => g.Count > 1));
            }
            return same;
        }

        private async Task<string?> HashAsync(Item item, int? upTo)
        {
            var before = _bytes;
            try
            {
                return await _reader.HashAsync(devices.Of(item.Path), item.Path, HashAlgorithmName.SHA256, count => Report(count), cancel, upTo).ConfigureAwait(false);
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException and not NoAnswerException)
            {
                Unread.Add(new ChangeFailure(item.Path, e.Message));
                return null;
            }
            finally
            {
                _files++;
                _bytes = before + Math.Min(item.Length, upTo ?? long.MaxValue);
                Report(0);
            }
        }

        private void Report(int count)
        {
            _bytes += count;
            progress?.Report(new OperationProgress(_files, _total, _bytes, _totalBytes));
        }
    }

    /// <param name="folders">Una o varias, de cualquier disco.</param>
    public async Task<Duplicates> FindAsync(IReadOnlyList<string> folders, DuplicateOptions options, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        var search = new Search(devices, progress, cancel);
        var byLength = new Dictionary<long, List<Item>>();
        foreach (var folder in folders)
        {
            var device = devices.Of(folder);
            if (await device.ListAsync(folder).ConfigureAwait(false) is null)
            {
                throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.FolderGone, folder);
            }

            await foreach (var walked in walker.WalkAsync(device, folder, new Walk(device.ListAsync, Shows), cancel).ConfigureAwait(false))
            {
                if (walked.Why is { } why)
                {
                    search.Unread.Add(new ChangeFailure(walked.Folder, why));
                }

                foreach (var item in (walked.Items ?? []).Where(i => i is { IsFolder: false, IsLink: false } && i.Length >= options.MinLength && Shows(i) && !Paths.IsEngineFile(i.Path)))
                {
                    if (!byLength.TryGetValue(item.Length, out var same))
                    {
                        byLength[item.Length] = same = [];
                    }

                    same.Add(item);
                }
            }
        }
        var groups = await search.SplitAsync([.. byLength.Values.Where(g => g.Count > 1)], _head).ConfigureAwait(false);
        // Los que caben en ese principio ya se leyeron enteros.
        List<List<Item>> found = [.. groups.Where(g => g[0].Length <= _head), .. await search.SplitAsync([.. groups.Where(g => g[0].Length > _head)], null).ConfigureAwait(false)];
        return new Duplicates([.. found.Select(ToGroup).OrderByDescending(g => g.Spare)], search.Unread);

        bool Shows(Item item) => options.Hidden || !item.IsHidden;

        static DuplicateGroup ToGroup(List<Item> same) =>
            new(same[0].Length, [.. same.Select(i => new Entry(i.Path, false, i.Length, i.LastWriteUtc, i.IsHidden)).OrderBy(e => e.Path, NaturalOrder.Instance)]);
    }
}
