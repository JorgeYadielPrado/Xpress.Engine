using System.Net;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next;

/// <summary>Monta el servidor: los módulos, el JSON, el contrato, los errores y las rutas.</summary>
internal static class ServerApp
{
    /// <summary>Un servidor para ese motor, que cierra con él. Solo escucha en este equipo. Puerto 0: uno libre.</summary>
    public static WebApplication Build(CopyEngine engine, int port)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services
            .AddCopyModule(engine)
            .AddJsonFormat()
            .AddContract()
            .AddErrorHandling(() => engine.Culture);   // el último

        var app = builder.Build();
        app.Services.GetRequiredService<CopyEngine>();   // desde ya es suyo: se cierra aunque nadie pida nada
        app.UseErrorHandling();
        app.MapOpenApi("/v1/openapi.json");
        app.MapGroup("/v1").WithResultStatus().MapEndpoints();
        return app;
    }
}
