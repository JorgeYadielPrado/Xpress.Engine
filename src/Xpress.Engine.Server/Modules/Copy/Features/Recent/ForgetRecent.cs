using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Recent;

/// <summary>Quita una de las recientes. Lo copiado no se toca.</summary>
internal sealed class ForgetRecent : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/recent/{id}", HandleAsync)
        .WithName("forgetRecent").WithSummary("Forgets one of the latest drops; what it copied is not touched.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result> HandleAsync(string id, RecentDrops recent, CopyErrors errors)
    {
        if (!await recent.RemoveAsync(id))
        {
            return errors.RecentNotFound;
        }

        return Result.Done;
    }
}
