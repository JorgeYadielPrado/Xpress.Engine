using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Un destino, como lo ve la app: igual en la lista de destinos y en la foto.</summary>
/// <param name="Session">Su sesión: la misma que en el historial. Cambia al empezar una nueva.</param>
/// <param name="Root">Dónde está.</param>
/// <param name="Name">El de su dispositivo, o el de la carpeta.</param>
/// <param name="Alias">El que se le puso.</param>
/// <param name="Kind">Qué dispositivo es; no viene si es una carpeta añadida a mano.</param>
/// <param name="State">Cómo está, en una palabra.</param>
/// <param name="IsPausing">En pausa, pero aún acaba el fichero que tenía a medias.</param>
/// <param name="IsSlow">Lleva un rato sin contestar.</param>
/// <param name="Free">Lo que le queda libre; no viene si no se sabe.</param>
/// <param name="FreeAfter">Lo que le quedará al acabar.</param>
/// <param name="Uuid">Qué aparato es, también desconectado; no viene si no lo lleva escrito.</param>
/// <param name="SecondsLeft">Lo que le falta; no viene si no se sabe.</param>
internal sealed record TargetView(
    int Id, Guid Session, string Root, string Name, string? Alias, DeviceKind? Kind, TargetState State, bool IsIsolated, bool IsConnected, bool IsPaused, bool IsPausing, bool IsSlow, int Priority, double Percent,
    TargetView.FileTotals Files, TargetView.SpeedNow Speed, long? Free, long? FreeAfter, long BytesLeft, int? SecondsLeft, TargetView.RamNow Ram, IReadOnlyList<TargetView.CopyingFile> Copying, Guid? Uuid)
{
    /// <param name="Total">Los que hay y los que faltan.</param>
    /// <param name="NoRoom">Los que no caben: no cuentan en los demás.</param>
    internal sealed record FileTotals(int Done, int Total, int Failed, int Skipped, int Cancelled, int Recopied, int NoRoom, long BytesDone, long BytesTotal, long BytesNoRoom);

    /// <summary>Bytes por segundo: la media de la sesión y lo de ahora.</summary>
    internal sealed record SpeedNow(double Average, double Current, int SecondsWorking);

    /// <summary>Lo leído que espera a escribirse en él, y hasta dónde puede llegar.</summary>
    internal sealed record RamNow(long InUse, long Limit);

    internal sealed record CopyingFile(long Id, string Path, long Written, long Length);

    public static TargetView Of(TargetSnapshot t) => new(
        t.Id.Value, t.Session, t.Root, DeviceLabels.NameIn(t.Labels, t.Root), t.Alias, DeviceLabels.KindIn(t.Labels), TargetStates.StateOf(t), t.Read == ReadMode.Isolated, t.IsConnected, t.IsPaused, t.IsPausing, t.IsSlow, t.Priority, Math.Round(t.Percent, 1),
        new FileTotals(t.Files.FilesDone, t.Files.FilesTotal, t.FilesFailed, t.Endings.Skipped, t.Endings.Cancelled, t.Endings.Recopied, t.Room.NoRoomFiles,
            t.Files.BytesDone, t.Files.BytesTotal, t.Room.NoRoomBytes),
        new SpeedNow(Math.Round(t.Speed.Average), Math.Round(t.Speed.Current), (int)t.Speed.Working.TotalSeconds),
        t.FreeNow, t.FreeAfter, t.BytesRemaining, (int?)t.Eta?.TotalSeconds, new RamNow(t.Ram.InUse, t.Ram.Limit),
        [.. t.Running.Select(r => new CopyingFile(r.Id.Value, r.DestinationPath, r.Written, r.Length))], t.Uuid);
}
