using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Tools;

/// <summary>Comprueba por detrás los ficheros de una lista de sumas guardada: si siguen como cuando se hizo.</summary>
internal sealed class CheckChecksums : IEndpoint
{
    /// <param name="List">El fichero con la lista: «.sha256», «.md5»…</param>
    internal sealed record Request(string List);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/checksums/check", HandleAsync)
        .WithName("checkChecksums").WithSummary("Checks the files of a saved checksum list, in the background.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, RunningOperations operations)
    {
        return Task.FromResult<Result<OperationStarted>>(operations.Add(new Reading<IReadOnlyList<CheckedFile>>(WorkKind.Check, [request.List], (progress, cancel) => explorer.Tools.CheckAsync(request.List, progress, cancel))));
    }
}
