using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Drafts;

/// <summary>Los perfiles con los que se prepara y cuál es el de todos. Solo se vuelve a mirar lo que con esto cambie.</summary>
internal sealed class ChangeDraftProfiles : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPut("/drafts/profiles", HandleAsync)
        .WithName("changeDraftProfiles").WithSummary("The profiles used while preparing, by name, and which one is used by the files without their own.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result> HandleAsync(DraftProfiles request, ConvertEngine engine, ConvertErrors errors)
    {
        if (request.All.Values.Select(one => errors.Check(one.Profile)).FirstOrDefault(wrong => wrong is not null) is { } wrong)
        {
            return Task.FromResult<Result>(wrong);
        }

        engine.Drafts.Use(request);
        return Task.FromResult(Result.Done);
    }
}
