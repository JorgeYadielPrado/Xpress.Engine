using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Sessions;

/// <summary>Guarda con un nombre lo que quedó sin terminar, para otro día.</summary>
internal sealed class SaveUnfinished : IEndpoint
{
    /// <param name="Replace">Si ya hay una con ese nombre, la cambia.</param>
    internal sealed record Request(string Name, bool Replace = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/unfinished/save", HandleAsync)
        .WithName("saveUnfinished").WithSummary("Saves what was left unfinished under a name.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict);

    private static Task<Result> HandleAsync(Request request, SavedSessions sessions)
    {
        return Task.FromResult<Result>(sessions.SaveUnfinished(request.Name, request.Replace));
    }
}
