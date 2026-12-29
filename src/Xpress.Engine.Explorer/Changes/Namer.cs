using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>
/// Crear una carpeta o un txt y cambiar un nombre. Es un momento: no espera el turno del disco, se hace mientras borra o copia. Un aparato que hace una sola
/// cosa a la vez lo hace al acabar el fichero que sube, antes del siguiente; mientras, los paneles ya lo enseñan.
/// </summary>
internal sealed class Namer(DeviceTable devices, CopyView copies, CopyGuard guard)
{
    public async Task<string> CreateFolderAsync(string parent, string name)
    {
        parent = FilePath.Full(parent);
        var path = FilePath.Join(parent, Requested.Name(name));
        var device = devices.Of(path);
        // Se apunta antes de esperar a nada: quien le cambie el nombre enseguida espera a que esté.
        var above = device.Edits.CreatedAsync(path);
        using var pending = device.Edits.Begin(new OpenEdit(EntryEdit.Creating, path));
        await above.ConfigureAwait(false);
        await ConnectedAsync(device).ConfigureAwait(false);
        if (device.Traits.OneThingAtATime)
        {
            // Con permiso del motor, para que lo haga entre un fichero y otro. Si el nombre está libre lo mira él: preguntarlo antes sería esperar otro turno.
            await using (await guard.AskAsync([path], CancellationToken.None).ConfigureAwait(false))
            {
                await device.CreateFolderAsync(path).ConfigureAwait(false);
            }

            return path;
        }
        // Una que aún no existe se puede tener abierta si le va a llegar algo.
        if (await device.LookAsync(parent).ConfigureAwait(false) is not { IsFolder: true } && !(await copies.InAsync(parent).ConfigureAwait(false)).IsComing)
        {
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.FolderGone, parent);
        }

        await FreeAsync(device, path).ConfigureAwait(false);
        await device.CreateFolderAsync(path).ConfigureAwait(false);
        return path;
    }

    /// <summary>Un txt vacío al lado de algo, con su nombre. Eso puede no estar ya.</summary>
    public async Task<string> CreateNoteAsync(string path)
    {
        path = FilePath.Full(path);
        Requested.NotWholeDisk(devices, path);
        var device = devices.Of(path);
        if (device.Traits.OneThingAtATime)
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.CannotWrite);
        }

        await ConnectedAsync(device).ConfigureAwait(false);
        // El punto de una carpeta es parte de su nombre: «Vol. 1» no pierde nada.
        var isFolder = await device.CheckAsync(path).ConfigureAwait(false) is { IsFolder: true };
        var note = FilePath.Join(FilePath.Parent(path)!, (isFolder ? FilePath.Name(path) : Path.GetFileNameWithoutExtension(path)) + ".txt");
        await device.CreateFileAsync(note).ConfigureAwait(false);
        return note;
    }

    public async Task<string> RenameAsync(string path, string name)
    {
        path = FilePath.Full(path);
        name = Requested.Name(name);
        Requested.NotWholeDisk(devices, path);
        var device = devices.Of(path);
        using var pending = device.Edits.Begin(new OpenEdit(EntryEdit.Renaming, path, name));
        await device.Edits.CreatedAsync(path).ConfigureAwait(false);
        await ConnectedAsync(device).ConfigureAwait(false);
        var to = FilePath.Join(FilePath.Parent(path)!, name);
        await using var permit = await guard.AskAsync([path, to], CancellationToken.None).ConfigureAwait(false);
        if (await device.CheckAsync(path).ConfigureAwait(false) is not { } item)
        {
            throw Texts.Error(m => new FileNotFoundException(m), TextKey.FileGone, path);
        }
        // Si solo cambian las mayúsculas, es él mismo.
        if (!Paths.Comparer.Equals(path, to) && !device.Traits.OneThingAtATime)
        {
            await FreeAsync(device, to).ConfigureAwait(false);
        }

        await device.MoveAsync(item, to).ConfigureAwait(false);
        permit.Renamed(path, to);
        return to;
    }

    private static async Task ConnectedAsync(Device device)
    {
        if (!await device.IsHereAsync().ConfigureAwait(false))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.NotConnected);
        }
    }

    private static async Task FreeAsync(Device device, string path)
    {
        if (await device.LookAsync(path).ConfigureAwait(false) is not null)
        {
            throw Texts.Error(m => new IOException(m), TextKey.AlreadyExists, FilePath.Name(path));
        }
    }
}
