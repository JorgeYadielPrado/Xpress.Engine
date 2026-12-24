using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Sessions;

/// <summary>Sigue lo que quedó sin terminar la vez anterior. El dispositivo que no esté, sigue cuando aparezca.</summary>
internal sealed class ContinueUnfinished : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPost("/unfinished/continue", HandleAsync)
        .WithName("continueUnfinished").WithSummary("Continues what was left unfinished last time.")
        .Fails(StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static async Task<Result<SessionContinuer.Continued>> HandleAsync(SessionContinuer sessions)
    {
        return await sessions.ContinueUnfinishedAsync();
    }
}
