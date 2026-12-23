using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Tools;

/// <summary>Calcula la suma de cada fichero por detrás, también los de dentro de las carpetas.</summary>
internal sealed class CalculateChecksums : IEndpoint
{
    internal sealed record Request(IReadOnlyList<string> Paths, ChecksumKind Kind = ChecksumKind.Sha256);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/checksums", HandleAsync)
        .WithName("calculateChecksums").WithSummary("Calculates the checksum of each file, in the background.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, RunningOperations operations)
    {
        return Task.FromResult<Result<OperationStarted>>(operations.Add(new Reading<IReadOnlyList<Checksum>>(WorkKind.Checksums, request.Paths, (progress, cancel) => explorer.Tools.ChecksumAsync(request.Paths, request.Kind, progress, cancel))));
    }
}
