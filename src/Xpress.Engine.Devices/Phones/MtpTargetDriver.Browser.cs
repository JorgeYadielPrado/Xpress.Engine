using Xpress.Engine.Copy;
using Xpress.Engine.Devices.Phones;

namespace Xpress.Engine.Devices;

/// <summary>El explorador del teléfono: mirar, crear carpetas, renombrar y borrar, por el mismo cable que la copia.</summary>
internal sealed partial class MtpTargetDriver
{
    /// <summary>
    /// Lo que espera mirar una carpeta a que el teléfono suelte una operación corta (una sonda, otra
    /// carpeta). Si está subiendo un fichero, no espera: enseña lo último que vio. Por defecto, 5 s.
    /// </summary>
    public TimeSpan BrowseWait { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Lo que esperan crear, renombrar, borrar y buscar a que termine el fichero en curso, y lo que
    /// aguantan que el teléfono diga que está ocupado. Por defecto, 30 min (un vídeo grande por USB 2).
    /// </summary>
    public TimeSpan EditWait { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Lo que hay en una carpeta, sin esperar a que acabe el fichero en curso: entonces, lo último que se vio.</summary>
    public PhoneListing Browse(string folder)
    {
        var where = Need();
        using var lease = _phone.Copying is null ? TryEnter(where, BrowseWait) : _phone.TryEnter(where.PnpId);
        if (lease is not null)
        {
            return new PhoneListing(ListWith(lease, where, folder, recursive: false));
        }
        // Ocupado copiando un fichero: lo último que se vio (también lo de la copia).
        return _phone.SeenAt(where.StorageId, folder) is { } seen
            ? new PhoneListing([.. seen.Entries.Where(Shown).Select(e => ToEntry(folder, e))], IsOld: true)
            : new PhoneListing(null, IsBusy: true);
    }

    /// <inheritdoc/>
    public IReadOnlyList<DriverEntry>? List(string folder, bool recursive = false, bool hidden = false)
    {
        var where = Need();
        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        return ListWith(lease, where, folder, recursive);
    }

    /// <inheritdoc/>
    public DriverEntry? Entry(string path)
    {
        // La raíz siempre está: no hace falta coger el teléfono (ni esperar a que termine un fichero).
        if (path.Length == 0)
        {
            return new DriverEntry("", true, 0, null);
        }

        var where = Need();
        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        var (folderPath, name) = Split(path);
        var folder = lease.Folder(where.StorageId, folderPath, create: false);
        return folder is not null && lease.List(folder).TryGetValue(name, out var entry) && Shown(entry) ? ToEntry(folderPath, entry) : null;
    }

    /// <inheritdoc/>
    public (long Free, long Total)? Space() =>
        _locate() is { Capacity: > 0 } where ? (where.Free, where.Capacity) : null;

    /// <inheritdoc/>
    public void CreateFolder(string path)
    {
        var where = Need();
        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        var (folderPath, name) = Split(path);
        var parent = lease.Folder(where.StorageId, folderPath, create: false)
            ?? throw DeviceTexts.Error(m => new DirectoryNotFoundException(m), PhoneProblem.PhoneFolderMissing, folderPath);
        if (lease.List(parent).ContainsKey(name))
        {
            throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneNameTaken, name);
        }

        string id;
        try
        {
            id = lease.Run(s => s.CreateFolder(parent, name));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            throw DeviceTexts.Error(m => new IOException(m, e), PhoneProblem.PhoneCreateFailed, name, e.Message);
        }
        // Nunca se da por creada una carpeta que el teléfono no enseña: se le pregunta por ella sola, no
        // se vuelve a leer la carpeta de arriba entera (con miles de fotos, tarda).
        var made = lease.Run(s => s.Entry(id));
        if (made is not { IsFolder: true })
        {
            throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneFolderNotCreated, name);
        }

        lease.Added(parent, made);
    }

    /// <inheritdoc/>
    public void Move(string from, string to)
    {
        var where = Need();
        var (fromFolder, fromName) = Split(from);
        var (toFolder, toName) = Split(to);
        // MTP renombra; mover a otra carpeta sería copiar y borrar.
        if (!string.Equals(fromFolder, toFolder, StringComparison.OrdinalIgnoreCase))
        {
            throw DeviceTexts.Error(m => new NotSupportedException(m), PhoneProblem.PhoneRenameSameFolder);
        }

        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        var parent = lease.Folder(where.StorageId, fromFolder, create: false)
            ?? throw DeviceTexts.Error(m => new DirectoryNotFoundException(m), PhoneProblem.PhoneFolderMissing, fromFolder);
        var entries = lease.List(parent);
        if (!entries.TryGetValue(fromName, out var entry))
        {
            throw DeviceTexts.Error(m => new FileNotFoundException(m), PhoneProblem.PhoneItemMissing, from);
        }
        // Solo cambia mayúsculas: es el mismo; si no, no se pisa a otro.
        if (!string.Equals(fromName, toName, StringComparison.OrdinalIgnoreCase) && entries.ContainsKey(toName))
        {
            throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneNameTaken, toName);
        }

        try
        {
            lease.Run(s => s.Rename(entry.Id, toName));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            throw DeviceTexts.Error(m => new IOException(m, e), PhoneProblem.PhoneRenameFailed, fromName, e.Message);
        }
        lease.Forget(parent);
        if (entry.IsFolder)
        {
            lease.ForgetTree(where.StorageId, from);   // el teléfono puede darle otro id
        }

        lease.List(parent);
    }

    /// <inheritdoc/>
    public void Delete(string path)
    {
        if (path.Length == 0)
        {
            throw DeviceTexts.Error(m => new InvalidOperationException(m), PhoneProblem.PhoneRootNotDeletable);
        }

        var where = Need();
        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        // Hay teléfonos que a veces dicen que no, o que sí y no lo borran: se vuelve a probar unas veces,
        // con una pausa corta, antes de darlo por fallido.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                DeleteOnce(lease, where, path);
                return;
            }
            catch (IOException e) when (attempt < DeleteAttempts
                && DeviceTexts.ProblemOf(e) is PhoneProblem.PhoneDeleteRefused or PhoneProblem.PhoneDeleteFailed or PhoneProblem.PhoneDeleteRefusedItem)
            {
                Thread.Sleep(DeleteRetryPause * attempt);
            }
        }
    }

    /// <summary>Intentos de borrar algo que el teléfono no borró a la primera. Por defecto, 3.</summary>
    public int DeleteAttempts { get; init; } = 3;

    /// <summary>Pausa antes del segundo intento de borrar (el tercero espera el doble). Por defecto, 300 ms.</summary>
    public TimeSpan DeleteRetryPause { get; init; } = TimeSpan.FromMilliseconds(300);

    private void DeleteOnce(MtpPhone.Lease lease, MtpLocation where, string path)
    {
        var (folderPath, name) = Split(path);
        var parent = lease.Folder(where.StorageId, folderPath, create: false);
        if (parent is null)
        {
            return;   // ya no está
        }
        // Lo de ahora, no lo visto: pudo cambiar desde fuera (el Explorador de Windows, el propio teléfono).
        lease.Forget(parent);
        if (!lease.List(parent).TryGetValue(name, out var entry))
        {
            return;   // ya no está
        }

        try
        {
            try
            { lease.Run(s => s.Delete(entry.Id)); }   // con lo de dentro (DeleteWithRecursion)
            catch (Exception e) when (entry.IsFolder && IsDeviceError(e) && !PhoneErrors.IsBusy(e))
            {
                // Hay teléfonos que no borran una carpeta con cosas dentro: se vacía y se vuelve a probar.
            }
            if (entry.IsFolder && StillThere())
            {
                DeleteInside(lease, entry.Id);
                lease.Run(s => s.Delete(entry.Id));
            }
        }
        catch (System.Runtime.InteropServices.COMException e)
        {
            throw DeviceTexts.Error(m => new IOException(m, e), PhoneProblem.PhoneDeleteFailed, name, e.Message);
        }
        finally
        {
            lease.Forget(parent);
            if (entry.IsFolder)
            {
                lease.ForgetTree(where.StorageId, path);
            }
        }
        // Se comprueba: solo está borrado si el teléfono ya no lo tiene.
        if (StillThere())
        {
            throw DeviceTexts.Error(m => new IOException(m), PhoneProblem.PhoneDeleteRefused, name);
        }

        bool StillThere()
        {
            lease.Forget(parent);
            return lease.List(parent).ContainsKey(name);
        }
    }

    /// <summary>Borra lo de dentro de una carpeta, de abajo arriba, sin pedir al teléfono que lo haga él.</summary>
    private void DeleteInside(MtpPhone.Lease lease, string folderId)
    {
        lease.Forget(folderId);
        foreach (var child in lease.List(folderId).Values.ToList())
        {
            if (child.IsFolder)
            {
                DeleteInside(lease, child.Id);
            }

            lease.Run(s => s.Delete(child.Id));
        }
        lease.Forget(folderId);
    }

    /// <summary>Con el teléfono cogido: lo de una carpeta, y con <paramref name="recursive"/> lo de todas las de dentro.</summary>
    /// <param name="wants">Lo que interesa; en una carpeta que no, no se entra. Null: todo.</param>
    private static List<DriverEntry>? ListWith(MtpPhone.Lease lease, MtpLocation where, string folder, bool recursive, Func<DriverEntry, bool>? wants = null)
    {
        var id = lease.Folder(where.StorageId, folder, create: false);
        if (id is null)
        {
            return null;
        }

        var result = new List<DriverEntry>();
        var pending = new Queue<(string Path, string Id)>();
        pending.Enqueue((folder, id));
        while (pending.TryDequeue(out var current))
        {
            foreach (var entry in lease.List(current.Id).Values.Where(Shown).Select(e => ToEntry(current.Path, e)))
            {
                if (wants?.Invoke(entry) == false)
                {
                    continue;
                }

                result.Add(entry);
                if (recursive && entry.IsFolder)
                {
                    // Por Folder: así queda su ruta para lo visto y su id en la caché.
                    pending.Enqueue((entry.Path, lease.Folder(where.StorageId, entry.Path, create: false)!));
                }
            }
        }
        return result;
    }

    /// <summary>Espera un poco a que suelte una operación corta; null si sigue ocupado.</summary>
    private MtpPhone.Lease? TryEnter(MtpLocation where, TimeSpan wait)
    {
        try
        {
            return _phone.Enter(where.PnpId, wait);
        }
        catch (IOException) { return null; }   // ocupado
    }

    // La marca de sesión no se enseña nunca.
    private static bool Shown(MtpEntry entry) => !string.Equals(entry.Name, Paths.SessionMarker, StringComparison.OrdinalIgnoreCase);

    private static DriverEntry ToEntry(string folder, MtpEntry entry) =>
        new(folder.Length == 0 ? entry.Name : folder + "/" + entry.Name, entry.IsFolder, entry.IsFolder ? 0 : entry.Length, entry.LastWriteUtc);
}

/// <summary>Lo que contesta un teléfono al mirar una carpeta suya.</summary>
/// <param name="Entries">Null: no existe o, con <paramref name="IsBusy"/>, no se sabe.</param>
/// <param name="IsOld">Está subiendo un fichero: es lo último que se vio.</param>
/// <param name="IsBusy">Está subiendo un fichero y esa carpeta no se vio nunca.</param>
internal sealed record PhoneListing(IReadOnlyList<DriverEntry>? Entries, bool IsOld = false, bool IsBusy = false);
