using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;

/// <summary>Lo que ve un cliente: los dispositivos por su nombre y cómo van. Nunca una ruta.</summary>
internal sealed record Progress(bool Paused, IReadOnlyList<Progress.Target> Targets, DateTimeOffset Updated)
{
    /// <param name="Speed">La de ahora: la media no dice si va o está parado.</param>
    internal sealed record Target(
        int Id, string Name, DeviceKind? Kind, TargetState State, double Percent, int FilesDone, int FilesTotal, int FilesFailed, int FilesNoRoom,
        long BytesDone, long BytesTotal, double Speed, int? EtaSeconds, FileNow? File);

    internal sealed record FileNow(string Name, double Percent);
}

/// <summary>Junta lo que ve un cliente.</summary>
internal sealed class ProgressTaker(CopyEngine engine, SeenDevices devices)
{
    public async Task<Progress> TakeAsync(bool showFiles)
    {
        var now = await engine.SnapshotAsync();
        return new Progress(now.IsPaused, [.. now.Targets.Where(IsShown).Select(t => Of(t, showFiles))], DateTimeOffset.Now);
    }

    /// <summary>Uno oculto, solo con trabajo.</summary>
    private bool IsShown(TargetSnapshot t) => TargetStates.StateOf(t) is TargetState.Copy or TargetState.Queued or TargetState.Paused || devices.At(t.Root) is not { Visible: false };

    private static Progress.Target Of(TargetSnapshot t, bool showFiles)
    {
        var state = TargetStates.StateOf(t);
        return new Progress.Target(
            t.Id.Value, NameOnly(t.Alias ?? DeviceLabels.NameIn(t.Labels, t.Root)), DeviceLabels.KindIn(t.Labels), state, Math.Round(t.Percent, 1),
            t.Files.FilesDone, t.Files.FilesTotal, t.FilesFailed, t.Room.NoRoomFiles, t.Files.BytesDone, t.Files.BytesTotal,
            state == TargetState.Copy ? Math.Round(t.Speed.Current) : 0,
            state is TargetState.Copy or TargetState.Queued ? (int?)t.Eta?.TotalSeconds : null,
            showFiles && t.Running is [var file, ..] ? new Progress.FileNow(NameOnly(file.DestinationPath), file.Length == 0 ? 100 : Math.Round(100.0 * file.Written / file.Length, 1)) : null);
    }

    private static string NameOnly(string name) => name.TrimEnd('/', '\\').Split('/', '\\')[^1];
}
