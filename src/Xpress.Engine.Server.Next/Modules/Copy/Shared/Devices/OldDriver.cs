using Xpress.Engine.Copy.Next;
using Old = Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

/// <summary>
/// Un driver del motor viejo, usado en el nuevo: así el driver MTP es el mismo en los dos. No hay
/// nada de copia aquí, solo pasar de un contrato al otro; en el corte, el driver MTP implementa el nuevo y esto se quita.
/// </summary>
internal sealed class OldDriver(Old.ITargetDriver old, bool phone = true) : ITargetDriver
{
    private int _started;

    /// <summary>Cuántos ficheros se empezaron por él.</summary>
    public int Started => Volatile.Read(ref _started);

    public string Root => old.Root;

    public DriverAbilities Can { get; } = new() { OneThingAtATime = phone, KeepsDate = old.Capabilities.SetsDate, Unbuffered = old.Capabilities.Unbuffered };

    public bool RootExists() => old.RootExists();

    public bool Responds() => old.Responds();

    public long? FreeSpace() => old.FreeSpace();

    public IReadOnlyList<DriverFile?> Stat(IReadOnlyList<string> paths) =>
        Do(() => (IReadOnlyList<DriverFile?>)[.. old.Stat(paths).Select(s => s is { } seen ? new DriverFile(seen.Length, seen.LastWriteUtc) : (DriverFile?)null)]);

    public IDriverPart Start(DriverWrite write, Action<string> left)
    {
        Interlocked.Increment(ref _started);
        var request = new Old.TargetPartRequest(write.Path, write.Length, write.LastWriteUtc, (Old.WriteMode)(int)write.Mode, Old.VerifyMode.Size);
        return new Part(Do(() => old.OpenPart(request, left)));
    }

    public bool DeletePart(string path) => old.DeletePart(path);

    public bool TryReadMarker(out Guid? session) => old.TryReadMarker(out session);

    public DateTime? MarkerWrittenUtc() => old.MarkerWrittenUtc();

    public void WriteMarker(Guid session) => Do(() =>
    {
        old.WriteMarker(session);
        return true;
    });

    public IDriverTree? Tree { get; } = old is Old.ITargetBrowser browser ? new Browser(browser) : null;

    private static T Do<T>(Func<T> ask)
    {
        try { return ask(); }
        catch (Exception e) when (Translated(e) is { } mine) { throw mine; }
    }

    private static ReasonException? Translated(Exception error) => Old.EngineErrors.ReasonOf(error) switch
    {
        null => null,
        Old.ReasonCode.TargetBusy => new ReasonException(ReasonCode.DeviceBusy),
        { } code => Enum.TryParse<ReasonCode>(code.ToString(), out var same) ? new ReasonException(same) : null,
    };

    private sealed class Part(Old.ITargetPart part) : IDriverPart
    {
        public string Path => part.Path;

        public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, long offset, CancellationToken cancel)
        {
            try { await part.WriteAsync(data, offset, cancel); }
            catch (Exception e) when (Translated(e) is { } mine) { throw mine; }
        }

        public async ValueTask CompleteAsync()
        {
            try { await part.CompleteAsync(CancellationToken.None); }
            catch (Exception e) when (Translated(e) is { } mine) { throw mine; }
        }

        public ValueTask<bool> AbortAsync() => part.AbortAsync();
    }

    private sealed class Browser(Old.ITargetBrowser browser) : IDriverTree
    {
        public IReadOnlyList<DriverEntry>? List(string folder, bool recursive, bool hidden) =>
            Do(() => browser.List(folder, recursive, hidden)?.Select(e => new DriverEntry(e.Path, e.IsFolder, e.Length, e.LastWriteUtc)).ToList());

        public void Delete(string path) => Do(() =>
        {
            browser.Delete(path);
            return true;
        });
    }
}
