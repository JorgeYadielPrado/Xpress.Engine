using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Given;

/// <summary>Cómo es ahora algo que se dio. También vale el nombre de su disco, para saber si sigue conectado.</summary>
internal sealed class LookAtGiven : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/given/entry", HandleAsync)
        .WithName("lookAtGiven").WithSummary("What a given path is like now; the name of its disk is also accepted.")
        .Fails(StatusCodes.Status403Forbidden);

    private static Task<Result<EntryFound>> HandleAsync(string name, GivenPaths given, CopyErrors errors)
    {
        return Task.FromResult<Result<EntryFound>>(given.Find(name, orDisk: true) is { } path ? new EntryFound(GivenReader.Look(path)) : errors.NotGiven);
    }
}
