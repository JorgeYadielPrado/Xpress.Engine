using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.History;

/// <summary>Lo que se hizo en un día, en total y en cada dispositivo.</summary>
/// <param name="Recopied">Volvió a copiarse algo que ese dispositivo ya había recibido: no es una entrega nueva.</param>
/// <param name="Failed">Lo que sigue sin copiarse.</param>
internal sealed record DaySummary(DateOnly Day, int Files, long Bytes, int Recopied, int Failed, int Deleted, long DeletedBytes, IReadOnlyList<DaySummary.Device> Devices)
{
    /// <param name="Session">La sesión: el mismo dispositivo puede salir dos veces si empezó otra.</param>
    /// <param name="Speed">Bytes por segundo de lo que copió el motor.</param>
    /// <param name="Items">Cada fichero una vez, con lo último que le pasó.</param>
    internal sealed record Device(
        Guid Session, string Name, string Root, DateTimeOffset Start, DateTimeOffset End, int Files, long Bytes, int Recopied, int Failed,
        int Deleted, long DeletedBytes, double Speed, IReadOnlyList<Item> Items);

    internal sealed record Item(string Path, long Size, DateTimeOffset At, HistoryEvent What, bool IsRecopy, string? Reason);

    public static DaySummary Of(DateOnly day, IReadOnlyList<HistoryEntry> entries)
    {
        var devices = entries.GroupBy(e => e.Session).Select(DeviceOf).OfType<Device>().OrderByDescending(d => d.End).ToList();
        return new DaySummary(day, devices.Sum(d => d.Files), devices.Sum(d => d.Bytes), devices.Sum(d => d.Recopied), devices.Sum(d => d.Failed),
            devices.Sum(d => d.Deleted), devices.Sum(d => d.DeletedBytes), devices);
    }

    /// <summary>Null, si no le pasó nada que contar.</summary>
    private static Device? DeviceOf(IGrouping<Guid, HistoryEntry> all)
    {
        var files = all.GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Select(f => new FileDay([.. f.OrderBy(e => e.At)])).Where(f => f.Counts).ToList();
        if (files.Count == 0) return null;
        var copies = files.SelectMany(f => f.Copies).ToList();
        var delivered = copies.Where(e => !e.IsRecopy).ToList();
        var gone = files.Select(f => f.Last).Where(e => e.Event == HistoryEvent.Deleted).ToList();
        var timed = copies.Where(e => e.Ms > 0).ToList();   // lo que copió otro programa no tiene tiempo
        var last = all.MaxBy(e => e.At)!;
        return new Device(all.Key, NameOf(last), last.Root, all.Min(e => e.At - TimeSpan.FromMilliseconds(e.Ms)), last.At,
            delivered.Count, delivered.Sum(e => e.Size), copies.Count - delivered.Count, files.Count(f => f.Last.Event == HistoryEvent.Failed),
            gone.Count, gone.Sum(e => e.Size), timed.Count == 0 ? 0 : Math.Round(timed.Sum(e => e.Size) * 1000.0 / timed.Sum(e => e.Ms)),
            [.. files.Select(f => f.Last).OrderBy(e => e.At).Select(e => new Item(e.Path, e.Size, e.At, e.Event, e.IsRecopy, e.Reason))]);
    }

    private static string NameOf(HistoryEntry entry) =>
        entry.Labels.GetValueOrDefault("name") is { Length: > 0 } name ? name
        : Path.GetFileName(Path.TrimEndingDirectorySeparator(entry.Root)) is { Length: > 0 } folder ? folder : entry.Root;
}
