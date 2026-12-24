using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Jobs;

/// <summary>Siguen por donde iban.</summary>
internal sealed class ResumeJobs : IEndpoint
{
    /// <param name="Ids">Los trabajos; los que ya no están no cuentan.</param>
    internal sealed record Request(IReadOnlySet<Guid> Ids);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/jobs/resume", HandleAsync)
        .WithName("resumeConversions").WithSummary("Goes on with paused conversions.");

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine)
    {
        engine.Queue.Resume(request.Ids);
        return Task.FromResult(Result.Done);
    }
}
