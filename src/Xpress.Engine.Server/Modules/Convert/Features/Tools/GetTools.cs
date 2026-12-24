using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Tools;

/// <summary>Si está FFmpeg y con qué tarjetas puede este equipo. La primera vez las prueba y tarda un momento.</summary>
internal sealed class GetTools : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/tools", HandleAsync)
        .WithName("getConvertTools").WithSummary("Whether FFmpeg is there, and which graphics cards really encode here.");

    private static async Task<Result<ToolsInfo>> HandleAsync(ConvertEngine engine, CancellationToken cancel)
    {
        return await engine.LookAtToolsAsync(cancel);
    }
}
