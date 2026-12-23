using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Features.Readers;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy;

/// <summary>Todo lo de copiar: su motor, lo que comparten sus funciones y sus errores. Sus rutas se encuentran solas.</summary>
internal static class CopyModule
{
    public static IServiceCollection AddCopyModule(this IServiceCollection services, CopyEngine engine) => services
        .AddSingleton(_ => engine)   // con factoría: el servidor lo cierra al parar
        .AddSingleton<RunningCopies>()
        .AddSingleton<TargetFinder>()
        .AddSingleton<ReaderFinder>()
        .AddSingleton<CopyErrors>()
        .AddExceptionHandler<CopyErrorHandler>();
}
