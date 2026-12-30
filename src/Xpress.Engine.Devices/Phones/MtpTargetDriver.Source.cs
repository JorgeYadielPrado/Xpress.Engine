using System.Runtime.InteropServices;
using Xpress.Engine.Copy;
using Xpress.Engine.Devices.Phones;

namespace Xpress.Engine.Devices;

/// <summary>Copiar desde el teléfono, por el mismo cable: un fichero cada vez, de principio a fin.</summary>
internal sealed partial class MtpTargetDriver
{
    /// <summary>
    /// Lo que se espera a que suelte lo que esté haciendo para mirar qué hay que copiar. Poco: quien pregunta tiene más cosas que mirar, y
    /// vuelve a preguntar. Por defecto, 2 s.
    /// </summary>
    public TimeSpan SourceWait { get; init; } = TimeSpan.FromSeconds(2);

    /// <inheritdoc/>
    public DriverEntry? Find(string path) => Ask(SourceWait, (lease, where) =>
    {
        if (path.Length == 0)
        {
            return new DriverEntry("", true, 0, null);
        }

        var (folderPath, name) = Split(path);
        var folder = lease.Folder(where.StorageId, folderPath, create: false);
        return folder is not null && lease.List(folder).TryGetValue(name, out var entry) && Shown(entry) ? ToEntry(folderPath, entry) : null;
    });

    /// <inheritdoc/>
    public IReadOnlyList<DriverEntry> Inside(string folder, Func<DriverEntry, bool> wants, Action<string, Exception> unread) =>
        Ask(SourceWait, (lease, where) => ListWith(lease, where, folder, recursive: true, wants)) ?? [];

    /// <inheritdoc/>
    IDriverReading IDriverSource.Open(string path)
    {
        var where = Need();
        var lease = _phone.Enter(where.PnpId, ProbeWait);
        try
        {
            var (entry, download) = Said(() =>
            {
                var found = Now(lease, where, path) ?? throw new FileNotFoundException(null, path);
                return (found, lease.Run(s => s.OpenFile(found.Id)));
            });
            lease.Copying(path);
            return new Reading(lease, download, entry);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>El fichero como es ahora, preguntándole a él: lo que se vio de su carpeta puede ser de antes.</summary>
    private static MtpEntry? Now(MtpPhone.Lease lease, MtpLocation where, string path)
    {
        var (folderPath, name) = Split(path);
        if (lease.Folder(where.StorageId, folderPath, create: false) is not { } folder)
        {
            return null;
        }

        if (Listed() is { } known && lease.Run(s => s.Entry(known.Id)) is { } same && string.Equals(same.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            return same;
        }

        lease.Forget(folder);
        return Listed();

        MtpEntry? Listed() => lease.List(folder).TryGetValue(name, out var entry) && !entry.IsFolder ? entry : null;
    }

    private T Ask<T>(TimeSpan wait, Func<MtpPhone.Lease, MtpLocation, T> question)
    {
        var where = Need();
        using var lease = _phone.Enter(where.PnpId, wait);
        return Said(() => question(lease, where));
    }

    /// <summary>Lo que diga el teléfono, en palabras del motor: ocupado, ya no atiende, o un fallo de lectura.</summary>
    private static T Said<T>(Func<T> operation)
    {
        try
        {
            return operation();
        }
        catch (Exception e) when (PhoneErrors.IsBusy(e)) { throw Busy(e); }
        catch (Exception e) when (PhoneErrors.IsUnreachable(e)) { throw Gone(e); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { throw new IOException(e.Message, e); }
    }

    /// <summary>Un fichero que se está leyendo: tiene el teléfono cogido hasta que se cierra.</summary>
    private sealed class Reading(MtpPhone.Lease lease, IMtpDownload download, MtpEntry entry) : IDriverReading
    {
        private readonly Lock _sync = new();
        private long _read;
        private bool _inCall;
        private bool _ended;

        public DriverFile Look() => InTurn(() => lease.Run(s => s.Entry(entry.Id)) is { } now
            ? new DriverFile(now.Length, now.LastWriteUtc) : throw new FileNotFoundException(null, entry.Name));

        public int Read(Memory<byte> into, long offset) => InTurn(() =>
        {
            // MTP solo lee a continuación: el motor nunca salta.
            if (offset != _read)
            {
                throw DeviceTexts.Error(m => new InvalidOperationException(m), PhoneProblem.PhoneReadNotSequential, offset, _read);
            }

            var piece = download.OptimalBufferSize is > 0 and var best && best < into.Length ? into[..best] : into;
            var got = lease.Once(_ => download.Read(piece.Span));
            _read += got;
            return got;
        });

        /// <summary>Se cierra al momento o, si aún hay una lectura sin volver, cuando vuelva: el teléfono no se suelta con ella en marcha.</summary>
        public void Dispose()
        {
            lock (_sync)
            {
                if (_ended)
                {
                    return;
                }

                _ended = true;
                if (_inCall)
                {
                    return;
                }
            }

            Close();
        }

        private T InTurn<T>(Func<T> operation)
        {
            lock (_sync)
            {
                ObjectDisposedException.ThrowIf(_ended, this);
                _inCall = true;
            }

            try
            {
                return Said(operation);
            }
            finally
            {
                bool closes;
                lock (_sync)
                {
                    _inCall = false;
                    closes = _ended;
                }

                if (closes)
                {
                    Close();
                }
            }
        }

        private void Close()
        {
            try
            {
                download.Dispose();
            }
            finally
            {
                lease.Copying(null);
                lease.Dispose();
            }
        }
    }
}
