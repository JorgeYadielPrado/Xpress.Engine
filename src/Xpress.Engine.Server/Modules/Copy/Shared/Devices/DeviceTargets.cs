using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Shared.Errors;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Devices;

/// <summary>Hace destino a un dispositivo: cómo se copia a él lo dicen los ajustes de su tipo.</summary>
internal sealed class DeviceTargets(CopyEngine engine, SettingsStore settings, DeviceSource source, FileExplorer explorer, SeenDevices seen, ServerTexts texts)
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
            await BringAsync(target, device);
        }
        else
        {
            var link = source.LinkTo(info.Root) ?? throw new ReasonException(ReasonCode.TargetDisconnected);
            target = await engine.AddTargetAsync(link.Driver, config with { WriteMode = WriteMode.Buffered }, data);
            explorer.Connect(info.Root, link.Files, link.Driver);
        }

        // Manda el de su marca; sin él (se la borraron), el que se recuerda de ese mismo volumen.
        var alias = device.IsFolder ? await target.AliasAsync() ?? device.Alias : device.Alias;
        if (alias is not null)
        {
            target.SetAlias(alias);
        }

        if (device.IsFolder)
        {
            await seen.NamedAsync(info, alias);
        }

        target.SetLabels(DeviceLabels.Of(device with { Alias = alias }));

        await explorer.SetAheadAsync(info.Root, device.ReadsAhead);
        return target;
    }

    /// <summary>
    /// Ya era destino por otro camino. Si aquel ya no está en la lista (le dieron letra), sigue por este; si está, es el mismo
    /// disco dos veces y no se pone otra.
    /// </summary>
    private async Task BringAsync(CopyTarget target, Device device)
    {
        if ((await engine.SnapshotAsync()).Targets.FirstOrDefault(t => t.Id == target.Id) is not { IsConnected: true } its || device.Holds(its.Root))
        {
            return;
        }

        if (seen.At(its.Root) is { } other)
        {
            throw new IOException(texts.Text("SameDisk", other.Alias ?? other.Name));
        }

        await target.ReconnectAsync(device.Info.Root);
    }
}
