using Xpress.Engine.Copy;
using Xpress.Engine.Explorer;
using Xpress.Engine.Explorer.Devices.RecycleBins;
using Xpress.Engine.Server.Modules.Copy.Features.Devices;
using Xpress.Engine.Server.Modules.Copy.Features.Explorer;
using Xpress.Engine.Server.Modules.Copy.Features.Favorites;
using Xpress.Engine.Server.Modules.Copy.Features.Live;
using Xpress.Engine.Server.Modules.Copy.Features.Readers;
using Xpress.Engine.Server.Modules.Copy.Features.Sessions;
using Xpress.Engine.Server.Modules.Copy.Features.Shell;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Shared;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Modules.Copy;

/// <summary>Todo lo de copiar: su motor, lo que comparten sus funciones y sus errores. Sus rutas se encuentran solas.</summary>
internal static class CopyModule
{
    public static IServiceCollection AddCopyModule(this IServiceCollection services, CopyModuleOptions options) => services
        .AddSingleton(options)
        .AddSingleton(options.Devices)
        .AddSingleton(new CopyFolders(options.Folder))
        .AddSingleton<SettingsStore>()
        .AddSingleton(CreateEngine)   // el servidor lo cierra al parar
        .AddSingleton(CreateExplorer)   // depende del motor: se cierra antes
        .AddSingleton<RunningCopies>()
        .AddSingleton<TargetFinder>()
        .AddSingleton<ReaderFinder>()
        .AddSingleton<CopyErrors>()
        .AddSingleton<IDiskTraffic, DiskTraffic>()
        .AddSingleton<ISpareRam, SpareRam>()
        .AddSingleton<SavedSessions>()
        .AddSingleton<SessionContinuer>()
        .AddHostedService<ReturningDevices>()
        .AddSingleton<DeviceChoices>()
        .AddSingleton<VolumeIds>()
        .AddSingleton<DeviceNames>()
        .AddSingleton<Lookalikes>()
        .AddSingleton<DeviceAliases>()
        .AddSingleton<SeenDevices>()
        .AddSingleton<ShownTargets>()
        .AddSingleton<NetworkShares>()
        .AddSingleton<DeviceTargets>()
        .AddSingleton<LostFolders>()
        .AddSingleton<DeviceAttacher>()
        .AddSingleton<DeviceWatcher>()
        .AddHostedService(s => s.GetRequiredService<DeviceWatcher>())
        .AddHostedService<BufferedFallback>()
        .AddSingleton<GivenPaths>()
        .AddSingleton<ComputerSources>()
        .AddSingleton<DropRules>()
        .AddSingleton<RecentDrops>()
        .AddSingleton<DropStarter>()
        .AddSingleton<FavoriteStore>()
        .AddSingleton<FavoriteViews>()
        .AddSingleton<NewFavorites>()
        .AddSingleton<RunningOperations>()
        .AddSingleton<OpenFolders>()
        .AddSingleton<ShellRequests>()
        .AddHostedService<ShellPipe>()
        .AddSingleton<SnapshotTaker>()
        .AddExceptionHandler<CopyErrorHandler>()
        .AddExceptionHandler<ExplorerErrorHandler>();

    private static CopyEngine CreateEngine(IServiceProvider services)
    {
        var folders = services.GetRequiredService<CopyFolders>();
        var options = services.GetRequiredService<SettingsStore>().Current.ForEngine();
        services.GetRequiredService<SavedSessions>().TakePrevious(options.SessionMarkerValidity);
        return CopyEngine.Create(options with { JournalPath = folders.Session, HistoryDir = folders.History }, new EngineServices
        {
            RecycleBin = SystemRecycleBin.Current,
            Throttle = services.GetRequiredService<CopyModuleOptions>().Throttle,
        });
    }

    private static FileExplorer CreateExplorer(IServiceProvider services)
    {
        var (settings, devices) = (services.GetRequiredService<SettingsStore>(), services.GetRequiredService<SeenDevices>());
        var explorer = settings.Current.Explorer;
        return new FileExplorer(services.GetRequiredService<CopyEngine>(), new ExplorerOptions
        {
            RecycleBin = SystemRecycleBin.Current,
            Views = explorer.ToViews(),
            TypeOf = root => devices.KindAt(root) switch { DeviceKind.Memory => DeviceType.Memory, DeviceKind.Phone => DeviceType.Phone, _ => DeviceType.Disk },
            TargetFor = root => settings.Current.ForPasting(devices.KindAt(root)),
            WatchOutside = explorer.WatchOutside,
            RecordOutsideDeletes = explorer.RecordOutsideDeletes,
            RecordOutsideCopies = explorer.RecordOutsideCopies,
        });
    }
}
