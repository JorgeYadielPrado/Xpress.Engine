using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Live;

/// <summary>Cómo está todo en un instante.</summary>
/// <param name="IsPaused">La pausa general.</param>
/// <param name="Devices">Los conectados, sean destinos o no.</param>
/// <param name="RamInUse">Lo leído que espera a escribirse, en bytes.</param>
/// <param name="Faults">Fallos del propio motor desde que arrancó: no los de los ficheros.</param>
internal sealed record SnapshotView(bool IsPaused, IReadOnlyList<DeviceView> Devices, IReadOnlyList<TargetView> Targets, IReadOnlyList<SnapshotView.Reader> Readers, long RamInUse, long RamCapacity, int Faults)
{
    /// <summary>La lectura de un disco de origen.</summary>
    /// <param name="FilesLeft">Lo que le falta, contando cada fichero una vez por destino.</param>
    /// <param name="Previous">El disco del que leía antes de cambiarlo.</param>
    internal sealed record Reader(
        Guid Id, string Volume, string? Previous, ReaderState State, bool IsPaused, int Parallel, int FilesLeft, long BytesLeft,
        int FilesRead, long BytesRead, double Speed, IReadOnlyList<Helper> Helpers, IReadOnlyList<ReadingNow> Reading);

    internal sealed record Helper(string Volume, string Folder);

    /// <param name="Targets">A qué destinos se lo da.</param>
    internal sealed record ReadingNow(string Volume, string Path, long Read, long Length, IReadOnlyList<int> Targets);

    public static async Task<SnapshotView> TakeAsync(CopyEngine engine, SeenDevices devices)
    {
        var now = await engine.SnapshotAsync();
        return new SnapshotView(now.IsPaused, [.. devices.Now.Select(d => DeviceView.Of(d, now.Targets))], [.. now.Targets.Select(TargetView.Of)], [.. now.Readers.Select(ReaderOf)], now.RamInUse, now.RamCapacity, now.Health.Faults);
    }

    private static Reader ReaderOf(ReaderSnapshot r) => new(
        r.Id, r.Volume, r.Previous, r.State, r.IsPaused, r.Parallel, r.Files, r.Bytes, r.Total.Files, r.Total.Bytes, Math.Round(r.Total.Speed),
        [.. r.Helpers.Select(h => new Helper(h.Volume, h.Folder))],
        [.. r.Reading.Select(f => new ReadingNow(f.Volume, f.Path, f.Read, f.Length, [.. f.Targets.Select(t => t.Value)]))]);
}
