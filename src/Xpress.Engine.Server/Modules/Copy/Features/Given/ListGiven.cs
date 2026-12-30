using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Given;

/// <summary>Lo que tiene justo dentro una carpeta que se dio.</summary>
internal sealed class ListGiven : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/given/folder", HandleAsync)
        .WithName("listGiven").WithSummary("What a given folder has, one level deep.")
        .Fails(StatusCodes.Status403Forbidden, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static Task<Result<FolderListed>> HandleAsync(string name, GivenPaths given, CopyErrors errors)
    {
        return Task.FromResult<Result<FolderListed>>(given.Find(name) is { } path ? new FolderListed(GivenReader.List(path)) : errors.NotGiven);
    }
}
