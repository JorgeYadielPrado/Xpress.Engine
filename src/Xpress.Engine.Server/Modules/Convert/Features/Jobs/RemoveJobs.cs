using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Los quita de la lista. Los que iban se cancelan antes; lo ya convertido no se toca.</summary>
internal sealed class RemoveJobs : IEndpoint
{
    /// <param name="Ids">Los trabajos; los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlySet<Guid> Ids);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs/remove", HandleAsync)
        .WithName("removeConversions").WithSummary("Takes conversions off the list; the ones running are cancelled first, and what is already converted stays.");

    private static async Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        await engine.Queue.RemoveAsync(request.Ids);
        return Result.Done;
    }
}
