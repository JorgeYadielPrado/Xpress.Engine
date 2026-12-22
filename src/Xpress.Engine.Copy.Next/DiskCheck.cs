using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Changes;
using Xpress.Engine.Copy.Next.Features.Inventory;
using Xpress.Engine.Copy.Next.Features.Sync;

namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Mira en el disco si lo que la sesión dejó en un destino sigue ahí, y lo cuenta. Quien tocó el disco no dice qué
/// borró: lo dice el disco. Ante la duda (no contesta, no se deja mirar, el dispositivo se fue) sigue contando.
/// </summary>
internal sealed class DiskCheck(ProbeKit probes, IDeviceProbe devices, TimeSpan limit)
{
    private const int AtOnce = 500;   // cada tanda tiene su plazo: miles en un disco lento no son un disco colgado

    /// <param name="items">Las rutas que hay que mirar (null: todo lo que dejó).</param>
    /// <param name="renames">Lo que cambió de nombre, en orden.</param>
    public async Task<InventoryTotals> RunAsync(TargetId target, IReadOnlyList<string>? items, IReadOnlyList<(string From, string To)> renames)
    {
        var gone = new List<Present>();
        var moved = new List<(Present, string)>();
        var view = (await probes.Inbox.AskAsync(new GetSyncViews([target])).ConfigureAwait(false)).FirstOrDefault();
        if (view is { Online: true })
        {
            var present = await probes.Inbox.AskAsync(new GetPresent(target, items)).ConfigureAwait(false);
            foreach (var some in present.Chunk(AtOnce))
            {
                var (_, seen) = await probes.TryAsync(() => Look(view.Root, some, renames), limit).ConfigureAwait(false);
                if (seen is null) break;
                gone.AddRange(seen.Gone);
                moved.AddRange(seen.Moved);
            }
        }
        return await probes.Inbox.AskAsync(new ReportDisk(target, gone, moved)).ConfigureAwait(false);
    }

    private sealed record Seen(List<Present> Gone, List<(Present What, string To)> Moved);

    /// <summary>Null si el dispositivo no está: entonces que falte un fichero no dice nada.</summary>
    private Seen? Look(string root, IReadOnlyList<Present> files, IReadOnlyList<(string From, string To)> renames)
    {
        var seen = new Seen([], []);
        foreach (var file in files)
        {
            var now = ChangeRules.After(file.Relative, renames);
            if (now != file.Relative && IsThere(Path.Combine(root, now))) seen.Moved.Add((file, now));
            else if (!IsThere(Path.Combine(root, file.Relative))) seen.Gone.Add(file);
        }
        return seen.Gone.Count == 0 || devices.Responds(root) ? seen : null;
    }

    private static bool IsThere(string path)
    {
        try { return !File.GetAttributes(path).HasFlag(FileAttributes.Directory); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }   // no se deja mirar: no se sabe
    }
}
