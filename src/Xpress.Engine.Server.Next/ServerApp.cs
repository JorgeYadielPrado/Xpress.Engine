using System.Net;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next;

/// <summary>Monta el servidor: los módulos, el JSON, el contrato, los errores y las rutas.</summary>
internal static class ServerApp
{
    /// <summary>Un servidor con sus módulos, que cierran con él. Solo escucha en este equipo.</summary>
    public static WebApplication Build(ServerOptions options)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, options.Port));
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services
            .AddCopyModule(options.ForCopy)
            .AddWebAccess()
            .AddJsonFormat()
            .AddContract()
            .AddErrorHandling(services => services.GetRequiredService<CopyEngine>().Culture);   // el último

        var app = builder.Build();
        app.Services.GetRequiredService<CopyEngine>();   // desde ya: se cierra aunque nadie pida nada
        app.UseCors();
        app.UseErrorHandling();
        app.MapOpenApi("/v1/openapi.json");
        app.MapGroup("/v1").WithResultStatus().MapEndpoints();
        return app;
    }
}
