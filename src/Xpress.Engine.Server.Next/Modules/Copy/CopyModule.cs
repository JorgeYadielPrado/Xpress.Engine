using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer;
using Xpress.Engine.Explorer.Devices.RecycleBins;
using Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Favorites;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Live;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Readers;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Shell;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Favorites;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using DeviceKind = Xpress.Engine.Devices.DeviceKind;

namespace Xpress.Engine.Server.Next.Modules.Copy;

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
        .AddSingleton<SavedSessions>()
        .AddSingleton<SessionContinuer>()
        .AddHostedService<ReturningDevices>()
        .AddSingleton<DeviceChoices>()
        .AddSingleton<DeviceNames>()
        .AddSingleton<SeenDevices>()
        .AddSingleton<ShownTargets>()
        .AddSingleton<NetworkShares>()
        .AddSingleton<DeviceTargets>()
        .AddSingleton<LostFolders>()
        .AddSingleton<DeviceAttacher>()
        .AddSingleton<DeviceWatcher>()
        .AddHostedService(s => s.GetRequiredService<DeviceWatcher>())
        .AddHostedService<BufferedFallback>()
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
        .AddSingleton<ProgressTaker>()
        .AddSingleton<ClientPageServer>()
        .AddHostedService(s => s.GetRequiredService<ClientPageServer>())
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
