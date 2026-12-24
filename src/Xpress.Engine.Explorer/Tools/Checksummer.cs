using System.Text;
using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer.Tools;

/// <summary>Suma ficheros, y comprueba los que ya tenían su suma guardada.</summary>
internal sealed class Checksummer(DeviceTable devices, Walker walker)
{
    /// <summary>La de cada fichero, también los de dentro de las carpetas, en orden.</summary>
    /// <param name="paths">Completas, sin lo que ya va dentro de otra.</param>
    public async Task<IReadOnlyList<Checksum>> SumAsync(IReadOnlyList<string> paths, ChecksumKind kind, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        List<(string Path, long Length, string? Problem)> files = [];
        foreach (var path in paths)
        {
            files.AddRange(await FilesAsync(path, cancel).ConfigureAwait(false));
        }

        return await SumAsync(files, _ => kind, progress, cancel).ConfigureAwait(false);
    }

    /// <summary>Comprueba los ficheros de una lista de sumas.</summary>
    public async Task<IReadOnlyList<CheckedFile>> CheckAsync(string list, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        list = FilePath.Full(list);
        var asked = ChecksumRules.Parse(await ReadTextAsync(list, cancel).ConfigureAwait(false), FilePath.Parent(list)!);
        if (asked.Count == 0)
        {
            throw Texts.Error(m => new ArgumentException(m), TextKey.NotChecksums, FilePath.Name(list));
        }

        List<(string, long, string?)> files = [];
        foreach (var (path, _, _) in asked)
        {
            files.Add(await devices.Of(path).CheckAsync(path).ConfigureAwait(false) is { IsFolder: false } i ? (path, i.Length, null) : (path, 0, Gone(path)));
        }

        var sums = await SumAsync(files, i => asked[i].Kind, progress, cancel).ConfigureAwait(false);
        return [.. sums.Select((s, i) => new CheckedFile(s.Path, s.Value == asked[i].Value, s.Problem))];
    }

    private async Task<IReadOnlyList<Checksum>> SumAsync(List<(string Path, long Length, string? Problem)> files, Func<int, ChecksumKind> kindOf, IProgress<OperationProgress>? progress, CancellationToken cancel)
    {
        var reader = new ContentReader();
        var (sums, bytes, total) = (new List<Checksum>(files.Count), 0L, files.Sum(f => f.Length));
        foreach (var (path, length, problem) in files)
        {
            var before = bytes;
            sums.Add(problem is not null ? new Checksum(path, null, problem) : await SumOneAsync(path).ConfigureAwait(false));
            bytes = before + length;
            Report(0);

            async Task<Checksum> SumOneAsync(string file)
            {
                try
                {
                    return new Checksum(file, await reader.HashAsync(devices.Of(file), file, ChecksumRules.NameOf(kindOf(sums.Count)), Report, cancel).ConfigureAwait(false));
                }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException and not NoAnswerException) { return new Checksum(file, null, e.Message); }
            }
        }
        return sums;

        void Report(int count)
        {
            bytes += count;
            progress?.Report(new OperationProgress(sums.Count, files.Count, bytes, total));
        }
    }

    private async Task<IReadOnlyList<(string, long, string?)>> FilesAsync(string path, CancellationToken cancel)
    {
        var device = devices.Of(path);
        if (await device.CheckAsync(path).ConfigureAwait(false) is not { } item)
        {
            return [(path, 0, Gone(path))];
        }

        if (!item.IsFolder)
        {
            return [(path, item.Length, null)];
        }

        List<(string, long, string?)> files = [];
        await foreach (var walked in walker.WalkAsync(device, path, new Walk(device.ListAsync, _ => true), cancel).ConfigureAwait(false))
        {
            if (walked.Why is { } why)
            {
                files.Add((walked.Folder, 0, why));
            }

            files.AddRange((walked.Items ?? []).Where(i => !i.IsFolder && !Paths.IsEngineFile(i.Path)).Select(i => (i.Path, i.Length, (string?)null)));
        }
        return [.. files.OrderBy(f => f.Item1, NaturalOrder.Instance)];
    }

    /// <summary>Una lista cabe de sobra en un trozo: decenas de miles de ficheros. Algo mayor es otra cosa.</summary>
    private async Task<string> ReadTextAsync(string path, CancellationToken cancel)
    {
        using var content = await devices.Of(path).OpenContentAsync(path).ConfigureAwait(false);
        var bytes = new byte[Content.Chunk];
        var count = await content.ReadAsync(bytes, cancel).ConfigureAwait(false);
        return count < bytes.Length ? Encoding.UTF8.GetString(bytes, 0, count) : "";
    }

    private static string Gone(string path) => Texts.Format(TextKey.FileGone, FilePath.Name(path));
}
