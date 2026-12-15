using Microsoft.Extensions.DependencyInjection;

namespace Xpress.Engine.Host.Endpoints;

/// <summary>Salud del engine y memoria del proceso.</summary>
internal static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        var engine = app.ServiceProvider.GetRequiredService<CopyEngine>();
        var settings = app.ServiceProvider.GetRequiredService<Settings>();

        app.MapGet("/api/health", () =>
        {
            var snapshot = engine.GetSnapshot();
            var health = snapshot.Health;
            var memory = ProcessMemory.Read();
            return new HealthView(
                // Degradado: el engine sigue vivo, pero algún servicio de fondo está reintentando.
                Ok: health is null || health.State != EngineHealth.Degraded,
                Engine: EngineStatus.HealthJson(health),
                // La cifra del engine es contabilidad; la del proceso es la real.
                Memory: new HealthMemoryView(
                    Mode: EngineStatus.MemoryModeText(engine),
                    BlockMemory: engine.Options.Memory.Blocks == BlockMemory.Native ? "native" : "managed",
                    NativeLive: engine.Memory.NativeLiveBytes,
                    snapshot.SharedRamInUse,
                    snapshot.SharedRamCapacity,
                    snapshot.SharedRamRetained,
                    SharedRamAuto: settings.SharedRamMb == 0,
                    Process: EngineStatus.ProcessJson(memory)));
        });
        return app;
    }
}
