using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Settings;

/// <summary>Cambia cuántos van a la vez y los hilos de cada uno, o lo para todo. Vale desde ya; los hilos, para los que empiecen después.</summary>
internal sealed class ChangeConvertSettings : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPut("/settings", HandleAsync)
        .WithName("changeConvertSettings").WithSummary("Changes how many conversions run at once (1 to 8) and the processor threads each one uses (0 for all, from the next one on), or pauses everything.");

    private static Task<Result<ConvertSettings>> HandleAsync(ConvertSettings request, ConvertEngine engine)
    {
        engine.Queue.Change(request);
        return Task.FromResult<Result<ConvertSettings>>(engine.Queue.Settings);
    }
}
