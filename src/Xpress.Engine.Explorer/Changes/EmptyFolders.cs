using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Quitar las carpetas que se quedaron vacías por encima de lo que se borró.</summary>
internal sealed class EmptyFolders(CopyGuard guard)
{
    /// <summary>De las más hondas a las de arriba, por debajo de <paramref name="upTo"/>. Lo que no se pueda, se queda: no se pidió.</summary>
    public async Task RemoveAsync(Device device, IReadOnlyList<string> deleted, string upTo, CancellationToken cancel)
    {
        foreach (var folder in Above(deleted, upTo))
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                // Con permiso del motor: puede que aún vaya a llegar algo a ella, o que sea la de un destino.
                await using (await guard.AskAsync([folder], cancel).ConfigureAwait(false))
                {
                    await RemoveIfEmptyAsync(device, folder).ConfigureAwait(false);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                continue;
            }
        }
    }

    private static async Task RemoveIfEmptyAsync(Device device, string folder)
    {
        if (await device.CheckAsync(folder).ConfigureAwait(false) is not { IsFolder: true, IsLink: false } item)
        {
            return;
        }

        if (await device.ListAsync(folder).ConfigureAwait(false) is not { } inside || inside.Any(i => i.IsFolder || !IsJunk(i)))
        {
            return;
        }

        foreach (var junk in inside)
        {
            await device.DeleteAsync(junk).ConfigureAwait(false);
        }

        await device.DeleteAsync(item).ConfigureAwait(false);
    }

    private static IEnumerable<string> Above(IReadOnlyList<string> deleted, string upTo)
    {
        var folders = new HashSet<string>(Paths.Comparer);
        foreach (var path in deleted)
        {
            for (var folder = FilePath.Parent(path); folder is not null && FilePath.IsIn(upTo, folder) && !Paths.Comparer.Equals(upTo, folder);
                 folder = FilePath.Parent(folder))
            {
                if (!folders.Add(folder))
                {
                    break;   // ya se subió por aquí
                }
            }
        }

        return folders.OrderByDescending(f => f.Length);
    }

    private static bool IsJunk(Item item) => item.IsHidden || FilePath.Name(item.Path).StartsWith('.');
}
