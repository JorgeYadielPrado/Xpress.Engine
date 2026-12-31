using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Given;

/// <summary>Todos los ficheros de una carpeta que se dio, también los de las de dentro.</summary>
internal sealed class WalkGiven : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/given/files", HandleAsync)
        .WithName("walkGiven").WithSummary("Every file inside a given folder, at any depth.")
        .Fails(StatusCodes.Status403Forbidden, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static Task<Result<FolderWalked>> HandleAsync(string name, GivenPaths given, CopyErrors errors)
    {
        return Task.FromResult<Result<FolderWalked>>(given.Find(name) is { } path ? GivenReader.Walk(path) : errors.NotGiven);
    }
}
