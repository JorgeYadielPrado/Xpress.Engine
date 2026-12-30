using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Computers;

/// <summary>Desde ya se puede copiar de otro equipo, por las rutas «computer://id/disco/…» que él dio. Si ya se conocía, cambia por dónde se le habla: lo que se copia sigue.</summary>
internal sealed class ConnectComputer : IEndpoint
{
    /// <param name="Url">Donde contesta su API, con «/v1» y lo que haga falta delante.</param>
    /// <param name="Key">Su clave; sin ella, no la pide.</param>
    /// <param name="Disks">Los discos en los que está lo que dio.</param>
    internal sealed record Request(string Url, IReadOnlyList<string> Disks, string? Key = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPut("/computers/{id}", HandleAsync)
        .WithName("connectComputer").WithSummary("Says how to reach another computer, to copy from it what it gave.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result> HandleAsync(string id, Request request, ComputerSources computers, CopyErrors errors)
    {
        if (!GivenNames.IsName(id) || !request.Disks.All(GivenNames.IsName) || !Uri.TryCreate(request.Url, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
        {
            return Task.FromResult<Result>(errors.ComputerNotValid);
        }

        computers.Connect(id, url, request.Key, request.Disks);
        return Task.FromResult(Result.Done);
    }
}
