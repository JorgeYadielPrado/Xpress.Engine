using System.Text;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices.Platforms.Mtp;

namespace Xpress.Engine.Devices;

/// <summary>
/// Un almacenamiento de un teléfono por MTP como destino (<see cref="ITargetDriver"/>). Escribe cada
/// fichero a trozos en su <c>.xpart</c> con el tamaño declarado, lo confirma, comprueba su tamaño y
/// solo entonces lo renombra a su nombre final. Cancelar descarta la subida y borra lo que quede.
/// <para>
/// Se pide con <see cref="MtpDeviceProvider.DriverFor"/>. Si el teléfono no sale en la lista (cable
/// quitado, bloqueado o en «Solo cargar»), <see cref="RootExists"/> es false y el destino pasa a
/// desconectado sin gastar reintentos.
/// </para>
/// <para>
/// También es su explorador (<see cref="ITargetBrowser"/>). Mientras sube un fichero el teléfono no
/// atiende a nadie más: mirar una carpeta enseña lo último que se vio en ella (lo de la copia
/// incluido) o, si nunca se vio, avisa de que está ocupado (<see cref="ReasonCode.TargetBusy"/>). Crear,
/// renombrar y borrar esperan a que termine el fichero en curso (<see cref="EditWait"/>).
/// </para>
/// </summary>
public sealed partial class MtpTargetDriver : ITargetDriver, ITargetBrowser
{
    private const string MarkerName = ".xpress-session";
    private const string PartSuffix = ".xpart";

    private readonly MtpPhone _phone;
    private readonly Func<MtpLocation?> _locate;
    // La última marca leída o escrita y de qué teléfono (PnpId): la sonda no coge un teléfono ocupado.
    private readonly Lock _markerSync = new();
    private (string PnpId, Guid? Marker)? _knownMarker;

    private void RememberMarker(string pnpId, Guid? marker)
    {
        lock (_markerSync) _knownMarker = (pnpId, marker);
    }

    /// <summary>El teléfono (para las pruebas: cogerlo como lo coge el explorador).</summary>
    internal MtpPhone Phone => _phone;

    internal MtpTargetDriver(string root, MtpPhone phone, Func<MtpLocation?> locate)
    {
        Root = root;
        _phone = phone;
        _locate = locate;
    }

    /// <summary><c>mtp://&lt;serie&gt;/&lt;almacenamiento&gt;/</c>: la clave del destino, nunca una carpeta.</summary>
    public string Root { get; }

    /// <summary>A trozos, en orden, con parcial y renombrado. No guarda la fecha en todos los teléfonos.</summary>
    public TargetDriverCapabilities Capabilities { get; } = new()
    {
        WritesInChunks = true,
        WritesAtOffset = false,
        Renames = true,
        SetsDate = false,
        Unbuffered = false,
        FileSystem = false,
    };

    /// <summary>Lo que espera una sonda (la marca, qué hay) a que termine el fichero en curso. Por defecto, 30 s.</summary>
    public TimeSpan ProbeWait { get; init; } = TimeSpan.FromSeconds(30);

    // La lista de teléfonos se lee en segundo plano: preguntar aquí nunca espera al teléfono.
    // Tras un error, además, se comprueba en el momento que se puede abrir (MtpPhone.Present).
    /// <inheritdoc/>
    public bool RootExists() => _locate() is { } where && !_phone.Hung && _phone.Present(where.PnpId, TimeSpan.FromSeconds(1));

    /// <inheritdoc/>
    public bool Responds() => RootExists();

    /// <inheritdoc/>
    public long? FreeSpace() => _locate()?.Free;

    /// <inheritdoc/>
    public IReadOnlyList<TargetFileStat?> Stat(IReadOnlyList<string> paths)
    {
        var where = Need();
        var result = new TargetFileStat?[paths.Count];
        using var lease = _phone.Enter(where.PnpId, ProbeWait);
        foreach (var group in Enumerable.Range(0, paths.Count).GroupBy(i => Split(paths[i]).Folder))
        {
            var folder = lease.Folder(where.StorageId, group.Key, create: false);
            if (folder is null) continue;   // la carpeta no está: ninguno de sus ficheros
            var entries = lease.List(folder);
            foreach (var i in group)
                if (entries.TryGetValue(Split(paths[i]).Name, out var entry) && !entry.IsFolder)
                    result[i] = new TargetFileStat(entry.Length, entry.LastWriteUtc ?? DateTime.MinValue);
        }
        return result;
    }

    /// <inheritdoc/>
    public ITargetPart OpenPart(TargetPartRequest request, Action<string>? abandoned = null)
    {
        var where = Need();
        // Espera su turno (el explorador o una subida a otro almacenamiento), pero no sin plazo: si no
        // llega, el fichero vuelve a la cola sin gastar reintentos (DeviceBusy) y lo intenta otra vez.
        var lease = _phone.Enter(where.PnpId, ProbeWait);
        try
        {
            var (folderPath, name) = Split(request.Path);
            var folder = lease.Folder(where.StorageId, folderPath, create: true)!;
            var partName = name + PartSuffix;
            // El parcial de un intento anterior se reemplaza.
            if (lease.List(folder).TryGetValue(partName, out var old)) lease.Run(s => s.Delete(old.Id));
            lease.Forget(folder);
            var upload = lease.Run(s => s.CreateFile(folder, partName, request.Length, request.LastWriteUtc));
            lease.Uploading(request.Path);
            return new Part(lease, upload, request, folder, folderPath, name);
        }
        catch (Exception e) when (MtpPhone.IsBusy(e))
        {
            lease.Dispose();
            throw Busy(e);
        }
        catch (Exception e) when (MtpPhone.IsUnreachable(e))
        {
            lease.Dispose();
            throw Gone(e);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public bool DeletePart(string path)
    {
        var where = _locate();
        if (where is null || !RootExists()) return false;
        try
        {
            using var lease = _phone.Enter(where.PnpId, ProbeWait);
            var (folderPath, name) = Split(path);
            var folder = lease.Folder(where.StorageId, folderPath, create: false);
            if (folder is null || !lease.List(folder).TryGetValue(name, out var entry)) return true;
            lease.Run(s => s.Delete(entry.Id));
            lease.Forget(folder);
            return true;
        }
        catch (Exception e) when (IsDeviceError(e))
        {
            return false;   // se volverá a intentar cuando vuelva
        }
    }

    /// <inheritdoc/>
    public Guid? ReadMarker() => TryReadMarker(out var marker) ? marker : null;

    /// <summary>
    /// La marca, o false si el teléfono está pero no dejó leerla (ocupado por Windows u otro programa,
    /// sin respuesta): no es lo mismo que no tenerla. Sin teléfono o sin la raíz, no hay marca (true, null).
    /// </summary>
    public bool TryReadMarker(out Guid? marker)
    {
        marker = null;
        var where = _locate();
        if (where is null || !RootExists()) return true;
        try
        {
            // Ocupado con trabajo nuestro: es el mismo teléfono (otro tendría otro PnpId), y su marca la
            // última que se vio. La sonda no le habla ni lo espera.
            var lease = _phone.TryEnter(where.PnpId);
            if (lease is null)
            {
                lock (_markerSync)
                    if (_knownMarker is { } known && known.PnpId == where.PnpId) { marker = known.Marker; return true; }
                lease = _phone.Enter(where.PnpId, ProbeWait);
            }
            using (lease)
            {
                if (lease.List(where.StorageId).TryGetValue(MarkerName, out var entry) && !entry.IsFolder)
                {
                    var bytes = lease.Run(s => s.Read(entry.Id, 256));
                    marker = Guid.TryParse(Encoding.UTF8.GetString(bytes).Trim(), out var id) ? id : null;
                }
                RememberMarker(where.PnpId, marker);
                return true;
            }
        }
        catch (Exception e) when (IsDeviceError(e))
        {
            marker = null;
            return false;   // no se dejó leer: no se sabe si la tiene
        }
    }

    /// <inheritdoc/>
    public void WriteMarker(Guid sessionId)
    {
        var where = Need();
        using var lease = _phone.Enter(where.PnpId, ProbeWait);
        var root = where.StorageId;
        if (lease.List(root).TryGetValue(MarkerName, out var old)) lease.Run(s => s.Delete(old.Id));
        lease.Forget(root);
        var data = Encoding.UTF8.GetBytes(sessionId.ToString("D"));
        lease.Run(s =>
        {
            using var upload = s.CreateFile(root, MarkerName, data.Length, DateTime.UtcNow);
            upload.Write(data);
            upload.Commit();
        });
        RememberMarker(where.PnpId, sessionId);
    }

    /// <inheritdoc/>
    public void DeleteMarker()
    {
        var where = Need();
        using var lease = _phone.Enter(where.PnpId, ProbeWait);
        if (!lease.List(where.StorageId).TryGetValue(MarkerName, out var old)) return;
        lease.Run(s => s.Delete(old.Id));
        lease.Forget(where.StorageId);
        RememberMarker(where.PnpId, null);
    }

    private MtpLocation Need() =>
        _locate() is { } where && !_phone.Hung && _phone.Present(where.PnpId, ProbeWait) ? where : throw EngineErrors.Reason(ReasonCode.TargetUnavailable, Root);

    /// <summary>«a/b/c.mp4» → («a/b», «c.mp4»).</summary>
    private static (string Folder, string Name) Split(string path)
    {
        var slash = path.LastIndexOf('/');
        return slash < 0 ? ("", path) : (path[..slash], path[(slash + 1)..]);
    }

    /// <summary>
    /// El teléfono contestó «ocupado» (otro programa, o él mismo tras borrar mucho) incluso tras
    /// repetir: no es un fallo del fichero, el motor lo vuelve a encolar sin gastar reintentos.
    /// </summary>
    private static IOException Busy(Exception e)
    {
        var busy = EngineErrors.Reason(ReasonCode.DeviceBusy);
        busy.Data["MtpError"] = e.Message;
        return busy;
    }

    /// <summary>
    /// El teléfono dejó de atender a mitad (se desconecta o reconecta): el destino no está y el motor
    /// lo espera sin gastar reintentos, en vez de dar el fichero por fallido.
    /// </summary>
    private static IOException Gone(Exception e)
    {
        var gone = EngineErrors.Reason(ReasonCode.TargetDisconnected);
        gone.Data["MtpError"] = e.Message;
        return gone;
    }

    private static bool IsDeviceError(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException;

    /// <summary>Una subida abierta: tiene el teléfono cogido hasta que se completa o se aborta.</summary>
    private sealed class Part(MtpPhone.Lease lease, IMtpUpload upload, TargetPartRequest request, string folder, string folderPath, string name) : ITargetPart
    {
        private long _written;
        private bool _committed;
        private bool _uploadOpen = true;

        public string Path => (folderPath.Length == 0 ? name : folderPath + "/" + name) + PartSuffix;

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_uploadOpen) throw EngineErrors.Message(m => new InvalidOperationException(m), MessageCode.PhoneUploadClosed);
            // MTP solo escribe a continuación: el engine nunca deja huecos.
            if (offset != _written) throw EngineErrors.Message(m => new InvalidOperationException(m), MessageCode.PhoneWriteNotSequential, offset, _written);
            if (_written + data.Length > request.Length) throw EngineErrors.Reason(ReasonCode.WrongSize, _written + data.Length, request.Length);
            var slice = upload.OptimalBufferSize > 0 ? upload.OptimalBufferSize : data.Length;
            for (var done = 0; done < data.Length; done += slice)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var piece = data.Slice(done, Math.Min(slice, data.Length - done));
                try { lease.Once(_ => upload.Write(piece.Span)); }
                catch (Exception e) when (MtpPhone.IsBusy(e)) { throw Busy(e); }
                catch (Exception e) when (MtpPhone.IsUnreachable(e)) { throw Gone(e); }
            }
            _written += data.Length;
            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (_written != request.Length)
                {
                    // MTP no confirma un objeto incompleto: se descarta.
                    lease.Once(_ => upload.Revert());
                    throw EngineErrors.Reason(ReasonCode.WrongSize, _written, request.Length);
                }
                lease.Once(_ => upload.Commit());
                _committed = true;
                CloseUpload();
                lease.Forget(folder);
                var entries = lease.List(folder);
                if (!entries.TryGetValue(name + PartSuffix, out var part))
                    throw EngineErrors.Reason(m => new IOException(m), ReasonCode.PhoneNotSaved, name + PartSuffix);
                // Verify.Size: el tamaño que dice el teléfono del objeto ya confirmado.
                if (request.Verify == VerifyMode.Size && part.Length != request.Length)
                {
                    lease.Run(s => s.Delete(part.Id));
                    lease.Forget(folder);
                    throw EngineErrors.Reason(ReasonCode.WrongSize, part.Length, request.Length);
                }
                // MTP no reemplaza al renombrar: se quita el de antes justo antes.
                if (entries.TryGetValue(name, out var previous) && !previous.IsFolder) lease.Run(s => s.Delete(previous.Id));
                lease.Run(s => s.Rename(part.Id, name));
                lease.Forget(folder);
                return ValueTask.CompletedTask;
            }
            catch (Exception e) when (MtpPhone.IsBusy(e))
            {
                throw Busy(e);
            }
            catch (Exception e) when (MtpPhone.IsUnreachable(e))
            {
                throw Gone(e);
            }
            finally
            {
                CloseUpload();
                lease.Uploading(null);
                lease.Dispose();
            }
        }

        public ValueTask<bool> AbortAsync()
        {
            try
            {
                if (!_committed && _uploadOpen) lease.Once(_ => upload.Revert());   // el teléfono descarta el objeto
                CloseUpload();
                // Hay teléfonos que dejan algo pese a Revert, o ya se confirmó: se borra.
                lease.Forget(folder);
                if (lease.List(folder).TryGetValue(name + PartSuffix, out var left)) lease.Run(s => s.Delete(left.Id));
                lease.Forget(folder);
                return ValueTask.FromResult(true);
            }
            catch (Exception e) when (IsDeviceError(e))
            {
                return ValueTask.FromResult(false);   // el engine lo borra cuando vuelva
            }
            finally
            {
                CloseUpload();
                lease.Uploading(null);
                lease.Dispose();
            }
        }

        private void CloseUpload()
        {
            if (!_uploadOpen) return;
            _uploadOpen = false;
            upload.Dispose();
        }
    }
}

/// <summary>Dónde está ahora un almacenamiento: el teléfono (PnP), el id del almacenamiento y su espacio libre.</summary>
internal sealed record MtpLocation(string PnpId, string StorageId, long Free, long Capacity = 0);
