using Xpress.Engine.Copy.Next;
using Xpress.Engine.Devices;
using Xpress.Engine.Devices.Platforms;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Devices;

/// <summary>Mira cada poco qué hay conectado. Lo que falle en una vuelta no quita la siguiente.</summary>
internal sealed class DeviceWatcher(
    DeviceSource source, SeenDevices seen, DeviceAttacher attacher, LostFolders folders, CopyEngine engine, SettingsStore settings, ILogger<DeviceWatcher> log) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromSeconds(1.5);

    private readonly LinuxAutoMount? _mounter = OperatingSystem.IsLinux() ? new LinuxAutoMount() : null;
    private readonly SemaphoreSlim _asked = new(0);

    /// <summary>Que mire ya: cambió algo de un dispositivo.</summary>
    public void LookNow() => _asked.Release();

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                var found = await Task.Run(List, stopping).WaitAsync(stopping);   // el sistema puede tardar: no retiene el cierre
                seen.Found(found);
                await folders.RestoreAsync(seen.Now);
                await attacher.AttachAsync(seen.Now);
            }
            catch (Exception e) when (!stopping.IsCancellationRequested)
            {
                log.LogError(e, "Devices");
            }
            await ((Task)_asked.WaitAsync(Every, stopping)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private IReadOnlyList<DeviceInfo> List()
    {
        if (settings.Current.Devices.AutoMount) MountNew();
        if (DeviceProvider.Phones is { } phones) phones.Culture = engine.Culture;
        return [.. source.Provider.List().Select(AtHome)];
    }

    private void MountNew()
    {
        foreach (var failed in _mounter?.MountNew().Where(m => !m.Mounted) ?? []) log.LogWarning("{Device}: {Detail}", failed.Device, failed.Detail);
    }

    /// <summary>El del equipo, en Mac y Linux, es la carpeta del usuario: en «/» no se puede escribir.</summary>
    private static DeviceInfo AtHome(DeviceInfo device) =>
        device.IsSystem && !OperatingSystem.IsWindows() ? device with { Root = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) } : device;
}
