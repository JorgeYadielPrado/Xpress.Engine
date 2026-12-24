using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Compara dos carpetas por detrás. No cambia nada.</summary>
internal sealed class CompareFolders : IEndpoint
{
    /// <param name="Deep">También las de dentro.</param>
    /// <param name="Contents">Lee los que ocupan lo mismo y los compara byte a byte.</param>
    /// <param name="IgnoreDates">Iguales si ocupan lo mismo.</param>
    /// <param name="ToleranceMs">Cuánto pueden separarse dos fechas y ser la misma.</param>
    internal sealed record Request(string Left, string Right, bool Deep = true, bool Contents = false, bool IgnoreDates = false, int ToleranceMs = 2000, bool Hidden = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/compare", HandleAsync)
        .WithName("compareFolders").WithSummary("Compares two folders in the background.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, RunningOperations operations)
    {
        var options = new CompareOptions
        {
            Deep = request.Deep,
            Contents = request.Contents,
            IgnoreDates = request.IgnoreDates,
            Tolerance = TimeSpan.FromMilliseconds(request.ToleranceMs),
            Hidden = request.Hidden,
        };
        return Task.FromResult<Result<OperationStarted>>(operations.Add(new Reading<Comparison>(WorkKind.Compare, [request.Left, request.Right],
            (progress, cancel) => explorer.Tools.CompareAsync(request.Left, request.Right, options, progress, cancel))));
    }
}
