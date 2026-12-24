using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Lo que falló o se canceló, otra vez a la cola.</summary>
internal sealed class RetryJobs : IEndpoint
{
    /// <param name="Ids">Los trabajos; los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlySet<Guid> Ids);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs/retry", HandleAsync)
        .WithName("retryConversions").WithSummary("Queues again what failed or was cancelled.");

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        engine.Queue.Retry(request.Ids);
        return Task.FromResult(Result.Done);
    }
}
