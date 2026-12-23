using Xpress.Engine.Copy;
using Xpress.Engine.Devices.Phones;

namespace Xpress.Engine.Devices;

/// <summary>El explorador del teléfono: mirar, crear carpetas, renombrar y borrar, por el mismo cable que la copia.</summary>
public sealed partial class MtpTargetDriver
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

    /// <summary>Crear y renombrar miran el nombre con el teléfono ya cogido: nadie pregunta antes.</summary>
    public bool ChecksNames => true;

    /// <inheritdoc/>
    public TargetListing Browse(string folder)
    {
        var where = Need();
        var lease = _phone.Uploading is null ? TryEnter(where, BrowseWait) : _phone.TryEnter(where.PnpId);
        if (lease is null)
        {
            // Ocupado subiendo: lo último que se vio (también lo de la copia), o que espere.
            if (_phone.SeenAt(where.StorageId, folder) is { } seen)
                return new TargetListing([.. seen.Entries.Where(Shown).Select(e => ToEntry(folder, e))], FromCache: true, AsOf: seen.AtUtc);
            throw EngineErrors.Reason(ReasonCode.TargetBusy, Root, NameOf(_phone.Uploading));
        }
        using (lease) return new TargetListing(ListWith(lease, where, folder, recursive: false));
    }

    /// <summary>
    /// Para el índice, que nunca es prioridad: mira solo si el teléfono está libre y nadie lo espera
    /// (borrar, renombrar, el explorador, la copia). Si no, null: el índice lo intenta luego.
    /// </summary>
    public TargetListing? BrowseIfIdle(string folder)
    {
        var where = Need();
        using var lease = _phone.TryEnterIdle(where.PnpId);
        return lease is null ? null : new TargetListing(ListWith(lease, where, folder, recursive: false));
    }

    /// <inheritdoc/>
    public IReadOnlyList<TargetEntry>? List(string folder, bool recursive = false, bool hidden = false)
    {
        var where = Need();
        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        return ListWith(lease, where, folder, recursive);
    }

    /// <inheritdoc/>
    public TargetEntry? Entry(string path)
    {
        // La raíz siempre está: no hace falta coger el teléfono (ni esperar a que termine un fichero).
        if (path.Length == 0) return new TargetEntry("", true, 0, DateTime.MinValue);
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
            ?? throw EngineErrors.Reason(m => new DirectoryNotFoundException(m), ReasonCode.PhoneFolderMissing, folderPath);
        if (lease.List(parent).ContainsKey(name)) throw EngineErrors.Reason(m => new IOException(m), ReasonCode.PhoneNameTaken, name);
        string id;
        try { id = lease.Run(s => s.CreateFolder(parent, name)); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            throw EngineErrors.Reason(m => new IOException(m, e), ReasonCode.PhoneCreateFailed, name, e.Message);
        }
        // Nunca se da por creada una carpeta que el teléfono no enseña: se le pregunta por ella sola, no
        // se vuelve a leer la carpeta de arriba entera (con miles de fotos, tarda).
        var made = lease.Run(s => s.Entry(id));
        if (made is not { IsFolder: true })
            throw EngineErrors.Reason(m => new IOException(m), ReasonCode.PhoneFolderNotCreated, name);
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
            throw EngineErrors.Message(m => new NotSupportedException(m), MessageCode.PhoneRenameSameFolder);
        using var lease = _phone.Enter(where.PnpId, EditWait, EditWait);
        var parent = lease.Folder(where.StorageId, fromFolder, create: false)
            ?? throw EngineErrors.Reason(m => new DirectoryNotFoundException(m), ReasonCode.PhoneFolderMissing, fromFolder);
        var entries = lease.List(parent);
        if (!entries.TryGetValue(fromName, out var entry)) throw EngineErrors.Reason(m => new FileNotFoundException(m), ReasonCode.PhoneItemMissing, from);
        // Solo cambia mayúsculas: es el mismo; si no, no se pisa a otro.
        if (!string.Equals(fromName, toName, StringComparison.OrdinalIgnoreCase) && entries.ContainsKey(toName))
            throw EngineErrors.Reason(m => new IOException(m), ReasonCode.PhoneNameTaken, toName);
        try { lease.Run(s => s.Rename(entry.Id, toName)); }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            throw EngineErrors.Reason(m => new IOException(m, e), ReasonCode.PhoneRenameFailed, fromName, e.Message);
        }
        lease.Forget(parent);
        if (entry.IsFolder) lease.ForgetTree(where.StorageId, from);   // el teléfono puede darle otro id
        lease.List(parent);
    }

    /// <inheritdoc/>
    public void Delete(string path)
    {
        if (path.Length == 0) throw EngineErrors.Message(m => new InvalidOperationException(m), MessageCode.PhoneRootNotDeletable);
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
                && EngineErrors.ReasonOf(e) is ReasonCode.PhoneDeleteRefused or ReasonCode.PhoneDeleteFailed or ReasonCode.PhoneDeleteRefusedItem)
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
        if (parent is null) return;   // ya no está
        // Lo de ahora, no lo visto: pudo cambiar desde fuera (el Explorador de Windows, el propio teléfono).
        lease.Forget(parent);
        if (!lease.List(parent).TryGetValue(name, out var entry)) return;   // ya no está
        try
        {
            try { lease.Run(s => s.Delete(entry.Id)); }   // con lo de dentro (DeleteWithRecursion)
            catch (Exception e) when (entry.IsFolder && IsDeviceError(e) && !MtpPhone.IsBusy(e))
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
            throw EngineErrors.Reason(m => new IOException(m, e), ReasonCode.PhoneDeleteFailed, name, e.Message);
        }
        finally
        {
            lease.Forget(parent);
            if (entry.IsFolder) lease.ForgetTree(where.StorageId, path);
        }
        // Se comprueba: solo está borrado si el teléfono ya no lo tiene.
        if (StillThere()) throw EngineErrors.Reason(m => new IOException(m), ReasonCode.PhoneDeleteRefused, name);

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
            if (child.IsFolder) DeleteInside(lease, child.Id);
            lease.Run(s => s.Delete(child.Id));
        }
        lease.Forget(folderId);
    }

    /// <summary>Con el teléfono cogido: lo de una carpeta, y con <paramref name="recursive"/> lo de todas las de dentro.</summary>
    private static List<TargetEntry>? ListWith(MtpPhone.Lease lease, MtpLocation where, string folder, bool recursive)
    {
        var id = lease.Folder(where.StorageId, folder, create: false);
        if (id is null) return null;
        var result = new List<TargetEntry>();
        var pending = new Queue<(string Path, string Id)>();
        pending.Enqueue((folder, id));
        while (pending.TryDequeue(out var current))
        {
            foreach (var entry in lease.List(current.Id).Values.Where(Shown))
            {
                result.Add(ToEntry(current.Path, entry));
                if (recursive && entry.IsFolder)
                {
                    var child = current.Path.Length == 0 ? entry.Name : current.Path + "/" + entry.Name;
                    // Por Folder: así queda su ruta para lo visto y su id en la caché.
                    pending.Enqueue((child, lease.Folder(where.StorageId, child, create: false)!));
                }
            }
        }
        return result;
    }

    /// <summary>Espera un poco a que suelte una operación corta; null si sigue ocupado.</summary>
    private MtpPhone.Lease? TryEnter(MtpLocation where, TimeSpan wait)
    {
        try { return _phone.Enter(where.PnpId, wait); }
        catch (IOException) { return null; }   // ocupado
    }

    // La marca de sesión no se enseña nunca.
    private static bool Shown(MtpEntry entry) => !string.Equals(entry.Name, MarkerName, StringComparison.OrdinalIgnoreCase);

    private static TargetEntry ToEntry(string folder, MtpEntry entry) =>
        new(folder.Length == 0 ? entry.Name : folder + "/" + entry.Name, entry.IsFolder, entry.IsFolder ? 0 : entry.Length, entry.LastWriteUtc ?? DateTime.MinValue);

    private static string NameOf(string? path) => path is null ? "" : path[(path.LastIndexOf('/') + 1)..];
}
