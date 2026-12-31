using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>Un disco de otro equipo, para copiar de él lo que dio. Nunca se escribe en él.</summary>
/// <param name="disk">Su nombre allí.</param>
internal sealed class ComputerDisk(string root, string disk, ComputerLink link) : ITargetDriver, IDriverSource
{
    /// <summary>Lo que se espera a que diga si está.</summary>
    private static readonly TimeSpan _soon = TimeSpan.FromSeconds(5);

    public string Root => root;

    public DriverAbilities Can { get; } = new() { KeepsDate = true, ComesBack = true, ReadsFromAnyByte = true };

    public IDriverSource Source => this;

    // ───────── si está ─────────

    /// <summary>Si contesta que ya no deja, está: no hay que esperarlo.</summary>
    public bool RootExists()
    {
        using var limit = new CancellationTokenSource(_soon);
        try
        {
            return link.Look(disk, limit.Token) is not null;
        }
        catch (UnauthorizedAccessException) { return true; }
        catch (IOException) { return false; }
    }

    public bool Responds() => RootExists();

    public long? FreeSpace() => null;

    public IReadOnlyList<DriverFile?> Stat(IReadOnlyList<string> paths) =>
        [.. paths.Select(p => Find(p) is { IsFolder: false } file ? new DriverFile(file.Length, file.LastWriteUtc) : (DriverFile?)null)];

    // ───────── leer ─────────

    public DriverEntry? Find(string path) => link.Look(NameOf(path)) is { } entry ? new DriverEntry(path, entry.IsFolder, entry.Length, entry.LastWriteUtc) : null;

    public IReadOnlyList<DriverEntry> Inside(string folder, Func<DriverEntry, bool> wants, Action<string, Exception> unread)
    {
        var (files, closed) = link.Walk(NameOf(folder));
        foreach (var inside in closed)
        {
            unread(Under(folder, inside.Name), new IOException(inside.Why));
        }

        var folders = new WantedFolders(path => wants(new DriverEntry(path, true, 0, null)));
        List<DriverEntry> found = [];
        foreach (var file in files ?? throw new ReasonException(ReasonCode.SourceMissing))
        {
            var entry = new DriverEntry(Under(folder, file.Name), false, file.Length, file.LastWriteUtc);
            if (!file.Name.Split('/').All(GivenNames.IsName))
            {
                unread(entry.Path, new ReasonException(ReasonCode.InvalidName));   // allí se puede llamar así; aquí, no
            }
            else if (folders.Has(entry.Path, folder) && wants(entry))
            {
                found.Add(entry);
            }
        }

        return found;
    }

    public IDriverReading Open(string path) => new ComputerFile(link, NameOf(path));

    private static string Under(string folder, string name) => folder.Length == 0 ? name : $"{folder}/{name}";

    private string NameOf(string path) => path.Length == 0 ? disk
        : path.Split('/').All(GivenNames.IsName) ? $"{disk}/{path}" : throw new ReasonException(ReasonCode.InvalidName);

    // ───────── escribir: no ─────────

    public IDriverPart Start(DriverWrite write, Action<string> left) => throw new NotSupportedException();

    public bool DeletePart(string path) => true;

    public bool TryReadMarker(out Guid? session)
    {
        session = null;
        return true;
    }

    public void WriteMarker(Guid session) => throw new NotSupportedException();
}
