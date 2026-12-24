using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Settings;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Hace destino a un dispositivo: cómo se copia a él lo dicen los ajustes de su tipo.</summary>
internal sealed class DeviceTargets(CopyEngine engine, SettingsStore settings, DeviceSource source, FileExplorer explorer)
{
    /// <summary>El destino que ya es, o uno nuevo si aún no lo era.</summary>
    public async Task<TargetId> OfAsync(Device device) =>
        device.TargetIn((await engine.SnapshotAsync()).Targets) is { IsConnected: true } target ? target.Id : (await AttachAsync(device)).Id;

    public async Task<CopyTarget> AttachAsync(Device device)
    {
        var info = device.Info;
        var isolated = device.Kind is DeviceKind.Memory or DeviceKind.Phone;
        var data = new DeviceData
        {
            Kind = isolated ? Xpress.Engine.Copy.DeviceKind.Memory : Xpress.Engine.Copy.DeviceKind.Disk,
            Identity = info.Identity,
            Label = info.Label,
            Model = info.Model,
            Format = info.FileSystem,
            TotalBytes = info.TotalBytes,
        };
        var config = settings.Current.ForDevice(device.Kind);
        CopyTarget target;
        if (device.IsFolder)
        {
            target = await engine.AddTargetAsync(info.Root, config, data);
        }
        else
        {
            var link = source.LinkTo(info.Root) ?? throw new ReasonException(ReasonCode.TargetDisconnected);
            target = await engine.AddTargetAsync(link.Driver, config with { WriteMode = WriteMode.Buffered }, data);
            explorer.Connect(info.Root, link.Files, link.Driver);
        }
        target.SetLabels(DeviceLabels.Of(device));
        if (device.Alias is { } alias)
        {
            target.SetAlias(alias);
        }

        await explorer.SetAheadAsync(info.Root, device.ReadsAhead);
        return target;
    }
}
