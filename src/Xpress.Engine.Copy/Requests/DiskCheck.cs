using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Changes;
using Xpress.Engine.Copy.Features.Connection;
using Xpress.Engine.Copy.Features.Inventory;

namespace Xpress.Engine.Copy;

/// <summary>
/// Mira en el disco si lo que la sesión dejó en un destino sigue ahí, y lo cuenta. Quien tocó el disco no dice qué
/// borró: lo dice el disco. Ante la duda (no contesta, no se deja mirar, el dispositivo se fue) sigue contando.
/// </summary>
internal sealed class DiskCheck(ProbeKit probes, IDevices devices, TimeSpan limit)
{
    private const int _atOnce = 500;   // cada tanda tiene su plazo: miles en un disco lento no son un disco colgado

    /// <param name="items">Las rutas que hay que mirar (null: todo lo que dejó).</param>
    /// <param name="renames">Lo que cambió de nombre, en orden.</param>
    /// <param name="by">Quién pudo cambiarlo.</param>
    public async Task<InventoryTotals> RunAsync(TargetId target, IReadOnlyList<string>? items, IReadOnlyList<(string From, string To)> renames, ChangedBy by)
    {
        var gone = new List<Present>();
        var moved = new List<(Present, string)>();
        if (await probes.Inbox.AskAsync(new GetPlace(target)).ConfigureAwait(false) is { } root)
        {
            var present = await probes.Inbox.AskAsync(new GetPresent(target, items)).ConfigureAwait(false);
            foreach (var some in present.Chunk(_atOnce))
            {
                var (_, seen) = await probes.TryAsync(() => Look(root, some, renames), limit).ConfigureAwait(false);
                if (seen is null)
                {
                    break;
                }

                gone.AddRange(seen.Gone);
                moved.AddRange(seen.Moved);
            }
        }
        return await probes.Inbox.AskAsync(new ReportDisk(target, gone, moved, by)).ConfigureAwait(false);
    }

    private sealed record Seen(List<Present> Gone, List<(Present What, string To)> Moved);

    /// <summary>Null si el dispositivo no está: entonces que falte un fichero no dice nada.</summary>
    private Seen? Look(string root, IReadOnlyList<Present> files, IReadOnlyList<(string From, string To)> renames)
    {
        var seen = new Seen([], []);
        foreach (var file in files)
        {
            var now = ChangeRules.After(file.Relative, renames);
            if (now != file.Relative && IsThere(DevicePath.Join(root, now)))
            {
                seen.Moved.Add((file, now));
            }
            else if (!IsThere(DevicePath.Join(root, file.Relative)))
            {
                seen.Gone.Add(file);
            }
        }
        return seen.Gone.Count == 0 || devices.At(root).Presence.Responds(root) ? seen : null;
    }

    private bool IsThere(string path) => devices.At(path).Files.MayBeThere(path);
}
