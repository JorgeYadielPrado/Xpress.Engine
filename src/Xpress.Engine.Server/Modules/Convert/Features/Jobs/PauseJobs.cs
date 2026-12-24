using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Los para tal como están; los que esperan, se saltan.</summary>
internal sealed class PauseJobs : IEndpoint
{
    /// <param name="Ids">Los trabajos; los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlySet<Guid> Ids);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs/pause", HandleAsync)
        .WithName("pauseConversions").WithSummary("Stops some conversions just where they are.");

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        engine.Queue.Pause(request.Ids);
        return Task.FromResult(Result.Done);
    }
}
