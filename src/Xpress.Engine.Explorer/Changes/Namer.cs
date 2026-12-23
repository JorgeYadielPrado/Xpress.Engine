using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Crear una carpeta y cambiar un nombre. Es un momento: no espera el turno del disco, se hace mientras borra o copia.</summary>
internal sealed class Namer(DeviceTable devices, CopyView copies, CopyGuard guard)
{
    public async Task<string> CreateFolderAsync(string parent, string name)
    {
        var path = Path.Combine(FilePath.Full(parent), Requested.Name(name));
        var device = await ConnectedAsync(path).ConfigureAwait(false);
        // Una que aún no existe se puede tener abierta si le va a llegar algo.
        if (await device.LookAsync(FilePath.Full(parent)).ConfigureAwait(false) is not { IsFolder: true } && !(await copies.InAsync(FilePath.Full(parent)).ConfigureAwait(false)).IsComing)
            throw new DirectoryNotFoundException(Texts.Format(TextKey.FolderGone, parent));
        await FreeAsync(device, path).ConfigureAwait(false);
        await device.EditAsync(e => e.CreateFolder(path)).ConfigureAwait(false);
        return path;
    }

    public async Task<string> RenameAsync(string path, string name)
    {
        path = FilePath.Full(path);
        name = Requested.Name(name);
        var device = await ConnectedAsync(path).ConfigureAwait(false);
        if (Path.GetDirectoryName(path) is not { } folder || Paths.Comparer.Equals(path, FilePath.Full(device.Root)))
            throw new ArgumentException(Texts.Format(TextKey.WholeDisk, path), nameof(path));
        var to = Path.Combine(folder, name);
        await using var permit = await guard.AskAsync([path, to], CancellationToken.None).ConfigureAwait(false);
        if (await device.LookAsync(path).ConfigureAwait(false) is not { } item) throw new FileNotFoundException(Texts.Format(TextKey.FileGone, path));
        if (!Paths.Comparer.Equals(path, to)) await FreeAsync(device, to).ConfigureAwait(false);   // si solo cambian las mayúsculas, es él mismo
        await device.EditAsync(e => e.Move(item, to)).ConfigureAwait(false);
        permit.Renamed(path, to);
        return to;
    }

    private async Task<Device> ConnectedAsync(string path)
    {
        var device = devices.Of(path);
        return await device.IsHereAsync().ConfigureAwait(false) ? device : throw new InvalidOperationException(Texts.Format(TextKey.NotConnected));
    }

    private static async Task FreeAsync(Device device, string path)
    {
        if (await device.LookAsync(path).ConfigureAwait(false) is not null) throw new IOException(Texts.Format(TextKey.AlreadyExists, Path.GetFileName(path)));
    }
}
