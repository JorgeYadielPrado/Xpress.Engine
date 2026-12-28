using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Settings;

/// <summary>Cuántos van a la vez y si está todo parado.</summary>
internal sealed class GetConvertSettings : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/settings", HandleAsync)
        .WithName("getConvertSettings").WithSummary("How many conversions run at once, the processor threads each one uses, and whether everything is paused.");

    private static Task<Result<ConvertSettings>> HandleAsync(ConvertEngine engine)
    {
        return Task.FromResult<Result<ConvertSettings>>(engine.Queue.Settings);
    }
}
