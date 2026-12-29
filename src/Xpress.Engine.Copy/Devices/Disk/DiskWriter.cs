using System.Collections.Concurrent;
using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// Escribir ficheros en un disco. El parcial de cada intento es <c>nombre.&lt;intento&gt;.xpart</c>, junto al destino.
/// </summary>
internal sealed class DiskWriter(IDiskFiles system, IIoErrors errors) : IDeviceWriter
{
    private readonly PartFolders _folders = new(system);

    /// <summary>
    /// Asíncrono: en macOS, con tres destinos a la vez, escribir con el manejador síncrono iba al
    /// doble de tiempo (medido).
    /// </summary>
    public IPart Start(string destination, long length, WriteMode mode, DateTime lastWriteUtc = default)
    {
        var path = PartNames.For(destination);
        try
        {
            var file = new PartFile(path, destination, length, _folders.In(destination, () => system.Create(path, length, mode)));
            return mode == WriteMode.Unbuffered ? new UnbufferedPart(system, errors, file) : new DiskPart(system, file);
        }
        catch (IOException e) when (mode == WriteMode.Unbuffered && errors.IsUnbufferedRejected(e.HResult))
        {
            throw new ReasonException(ReasonCode.UnbufferedNotSupported);
        }
    }

    /// <summary>Lo copia el sistema entero, sin asegurarlo: asegurar cada pequeño multiplica el tiempo por ocho.</summary>
    public async Task<IPart> CopyAsync(string source, string destination, long length, CancellationToken cancel)
    {
        var path = PartNames.For(destination);
        try
        {
            await Task.Run(() => _folders.In(destination, () =>
            {
                File.Copy(source, path, overwrite: false);
                return true;
            }), CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            Discard(path);
            throw;
        }
        return new DiskPart(system, new PartFile(path, destination, length, null));
    }

    public bool Discard(string part) => Quit(system, part);

    internal static bool Quit(IDiskFiles system, string part)
    {
        try
        {
            try
            {
                return system.DeleteFile(part);
            }
            catch (UnauthorizedAccessException) when (Unlock(part))
            {
                return system.DeleteFile(part);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);   // se queda: nunca engaña a nadie, no tiene su nombre final
            return false;
        }
    }

    /// <summary>
    /// Windows no deja borrar ni sustituir uno de solo lectura: se le quita. Contesta si lo era. Se mira solo cuando se niega, para
    /// no añadir otra operación de disco por fichero.
    /// </summary>
    internal static bool Unlock(string path)
    {
        var file = new FileInfo(path);
        if (file is not { Exists: true, IsReadOnly: true })
        {
            return false;
        }

        file.IsReadOnly = false;
        return true;
    }
}

/// <summary>El fichero de un parcial.</summary>
/// <param name="Path">Dónde se escribe.</param>
/// <param name="Destination">El nombre que tomará.</param>
/// <param name="Length">Lo que va a medir.</param>
/// <param name="Handle">Abierto para escribir; null si lo copió el sistema de una vez.</param>
internal sealed record PartFile(string Path, string Destination, long Length, SafeFileHandle? Handle);

/// <summary>Un fichero a medio escribir en un disco.</summary>
internal class DiskPart(IDiskFiles system, PartFile file) : IPart
{
    protected PartFile Part { get; } = file;

    public string Path => Part.Path;

    public virtual long SecureEvery => system.FlushEvery;

    public virtual ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel) => RandomAccess.WriteAsync(Part.Handle!, data, offset, cancel);

    public void Secure()
    {
        if (Part.Handle is { } handle)
        {
            system.Flush(handle);
        }
    }

    public void Seal(DateTime lastWriteUtc)
    {
        Part.Handle?.Dispose();
        Finish();
        if (new FileInfo(Path).Length != Part.Length)
        {
            throw new ReasonException(ReasonCode.SourceChanged);
        }

        // Un celular puede no decir la fecha de lo suyo: se queda la de ahora.
        if (lastWriteUtc != default && (Part.Handle is not null || !system.CopyKeepsDate))
        {
            File.SetLastWriteTimeUtc(Path, lastWriteUtc);
        }

        try
        {
            File.Move(Path, Part.Destination, overwrite: true);
        }
        catch (UnauthorizedAccessException) when (DiskWriter.Unlock(Part.Destination))
        {
            File.Move(Path, Part.Destination, overwrite: true);
        }
    }

    /// <summary>Ya cerrado, lo que falte para que sea el fichero.</summary>
    protected virtual void Finish()
    {
    }

    public bool Discard()
    {
        Empty();
        Part.Handle?.Dispose();
        return DiskWriter.Quit(system, Path);
    }

    /// <summary>
    /// Vacío antes de cerrarlo: en Windows nace con su tamaño final, y cerrarlo a medias obliga al sistema a rellenar con
    /// ceros lo que falta. En una memoria lenta, cancelar tardaba minutos.
    /// </summary>
    private void Empty()
    {
        if (Part.Handle is not { IsClosed: false } handle)
        {
            return;
        }

        try
        {
            RandomAccess.SetLength(handle, 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);   // el disco pudo irse: se cierra y se borra igual, ahora o cuando vuelva
        }
    }
}

/// <summary>
/// Uno que se escribe sin la caché del sistema: lo escrito va al ritmo del disco y no llena la caché. Va alineado; el último
/// trozo, rellenado, y al final se recorta.
/// </summary>
internal sealed class UnbufferedPart(IDiskFiles system, IIoErrors errors, PartFile file) : DiskPart(system, file)
{
    private readonly AlignedBuffer _aligned = new();

    /// <summary>No hay caché que vaciar: basta al final.</summary>
    public override long SecureEvery => long.MaxValue;

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel)
    {
        if (offset % IDiskFiles.Alignment != 0)
        {
            throw new ReasonException(ReasonCode.IncompleteWrite);
        }

        try
        {
            await RandomAccess.WriteAsync(Part.Handle!, _aligned.Align(data), offset, cancel).ConfigureAwait(false);
        }
        catch (IOException e) when (errors.IsUnbufferedRejected(e.HResult))
        {
            throw new ReasonException(ReasonCode.UnbufferedNotSupported);   // hay quien lo acepta al abrir y no al escribir (SMB)
        }
    }

    protected override void Finish()
    {
        if (Part.Length % IDiskFiles.Alignment == 0)
        {
            return;   // el último no se rellenó
        }

        using var whole = File.OpenHandle(Path, FileMode.Open, FileAccess.Write, FileShare.None);
        RandomAccess.SetLength(whole, Part.Length);
    }
}

/// <summary>
/// Las carpetas de destino en las que ya se escribió. La primera vez que se entra en una que ya existía se
/// quitan los parciales huérfanos: los que dejó un apagón o un cierre a la fuerza. Cada intento usa un nombre
/// distinto, así que nadie los pisaría nunca. Pieza hoja segura entre hilos.
/// </summary>
internal sealed class PartFolders(IDiskFiles system)
{
    private readonly ConcurrentDictionary<string, bool> _seen = new(Paths.Comparer);

    /// <summary>
    /// Hace algo en la carpeta de <paramref name="destination"/>, creándola si falta. Una ya vista no se vuelve a mirar: con miles
    /// de pequeños, sería otra operación de disco por cada uno. Si alguien la borró mientras tanto, se crea otra vez.
    /// </summary>
    public T In<T>(string destination, Func<T> work)
    {
        var folder = Path.GetDirectoryName(destination)!;
        if (_seen.TryAdd(folder, true))
        {
            Prepare(folder);
        }

        try
        {
            return work();
        }
        catch (DirectoryNotFoundException)
        {
            Directory.CreateDirectory(folder);
            return work();
        }
    }

    /// <summary>La primera vez. Aún no hay nada de este motor escribiéndose en ella.</summary>
    private void Prepare(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Directory.CreateDirectory(folder);
            return;
        }
        try
        {
            foreach (var part in Directory.EnumerateFiles(folder, PartNames.Pattern))
            {
                if (PartNames.IsOurs(part) && !InUse(part))
                {
                    DiskWriter.Quit(system, part);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);   // limpiar nunca impide copiar
        }
    }

    /// <summary>Otro motor (otra app) lo está escribiendo ahora: los parciales se abren en exclusiva.</summary>
    private static bool InUse(string part)
    {
        try
        {
            using var only = File.OpenHandle(part, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
