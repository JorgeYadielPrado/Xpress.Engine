using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Los cancela. Contesta cuando ya no queda nada suyo a medias.</summary>
internal sealed class CancelJobs : IEndpoint
{
    /// <param name="Ids">Los trabajos; los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlySet<Guid> Ids);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs/cancel", HandleAsync)
        .WithName("cancelConversions").WithSummary("Cancels conversions; answers when nothing of them is left.");

    private static async Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        await engine.Queue.CancelAsync(request.Ids);
        return Result.Done;
    }
}
