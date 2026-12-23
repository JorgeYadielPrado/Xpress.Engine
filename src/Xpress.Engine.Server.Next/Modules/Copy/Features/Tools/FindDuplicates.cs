using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Tools;

/// <summary>Busca los ficheros repetidos de unas carpetas por detrás, se llamen como se llamen.</summary>
internal sealed class FindDuplicates : IEndpoint
{
    /// <param name="MinLength">Los más pequeños no se miran.</param>
    internal sealed record Request(IReadOnlyList<string> Folders, long MinLength = 1, bool Hidden = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/duplicates", HandleAsync)
        .WithName("findDuplicates").WithSummary("Looks for files with the same content, in the background.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, RunningOperations operations)
    {
        var options = new DuplicateOptions { MinLength = request.MinLength, Hidden = request.Hidden };
        return Task.FromResult<Result<OperationStarted>>(operations.Add(new Reading<Duplicates>(WorkKind.Duplicates, request.Folders, (progress, cancel) => explorer.Tools.FindDuplicatesAsync(request.Folders, options, progress, cancel))));
    }
}
