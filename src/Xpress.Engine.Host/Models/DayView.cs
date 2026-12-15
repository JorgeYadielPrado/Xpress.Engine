namespace Xpress.Engine.Host.Models;

internal sealed record DayView(string Date, DayTotals Totals, IReadOnlyList<DayDevice> Devices);
internal sealed record DayTotals(int Devices, int Files, long Bytes, int Recopies, int Errors)
{
    /// <summary>Ficheros borrados del dispositivo y lo que ocupaban.</summary>
    public int Deleted { get; init; }
    public long DeletedBytes { get; init; }
}
internal sealed record DayDevice(Guid Session, string Name, string Kind, string Root, DateTime Start, DateTime End,
    int Files, long Bytes, int Recopies, int Errors, double Speed, IReadOnlyList<DayFile> Items)
{
    public int Deleted { get; init; }
    public long DeletedBytes { get; init; }
}
internal sealed record DayFile(string Path, long Size, DateTime At, bool IsRecopy, bool Failed, string? Reason)
{
    /// <summary>Borrado del dispositivo (no copiado).</summary>
    public bool Deleted { get; init; }
}
