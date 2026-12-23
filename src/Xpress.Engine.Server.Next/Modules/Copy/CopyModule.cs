using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Copies;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Readers;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

namespace Xpress.Engine.Server.Next.Modules.Copy;

/// <summary>Todo lo de copiar: su motor, lo que comparten sus funciones y sus errores. Sus rutas se encuentran solas.</summary>
internal static class CopyModule
{
    /// <param name="folder">Dónde guarda lo suyo.</param>
    /// <param name="devices">De dónde salen los dispositivos.</param>
    public static IServiceCollection AddCopyModule(this IServiceCollection services, string folder, DeviceSource devices) => services
        .AddSingleton(new CopyFolders(folder))
        .AddSingleton<SettingsStore>()
        .AddSingleton(CreateEngine)   // el servidor lo cierra al parar
        .AddSingleton<RunningCopies>()
        .AddSingleton<TargetFinder>()
        .AddSingleton<ReaderFinder>()
        .AddSingleton<CopyErrors>()
        .AddSingleton<SavedSessions>()
        .AddSingleton<SessionContinuer>()
        .AddHostedService<ReturningDevices>()
        .AddSingleton(devices)
        .AddSingleton<DeviceChoices>()
        .AddSingleton<DeviceNames>()
        .AddSingleton<SeenDevices>()
        .AddSingleton<LostFolders>()
        .AddSingleton<DeviceAttacher>()
        .AddSingleton<DeviceWatcher>()
        .AddHostedService(s => s.GetRequiredService<DeviceWatcher>())
        .AddHostedService<BufferedFallback>()
        .AddSingleton<DropRules>()
        .AddExceptionHandler<CopyErrorHandler>();

    private static CopyEngine CreateEngine(IServiceProvider services)
    {
        var folders = services.GetRequiredService<CopyFolders>();
        var options = services.GetRequiredService<SettingsStore>().Current.ForEngine();
        services.GetRequiredService<SavedSessions>().TakePrevious(options.SessionMarkerValidity);
        return CopyEngine.Create(options with { JournalPath = folders.Session, HistoryDir = folders.History }, new EngineServices { RecycleBin = new SystemRecycleBin() });
    }
}
