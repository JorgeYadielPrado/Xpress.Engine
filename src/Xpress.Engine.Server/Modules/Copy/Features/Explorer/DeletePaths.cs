using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Borra ficheros y carpetas por detrás. Donde no se deja borrar, no.</summary>
internal sealed class DeletePaths : IEndpoint
{
    /// <param name="ToTrash">A la papelera del sistema. Si el disco no tiene, falla y lo dice.</param>
    internal sealed record Request(IReadOnlyList<string> Paths, bool ToTrash = false);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/delete", HandleAsync)
        .WithName("deletePaths").WithSummary("Deletes files and folders in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, SeenDevices devices, RunningOperations operations)
    {
        if (devices.RefusesDelete(request.Paths) is { } refused)
        {
            return Task.FromResult<Result<OperationStarted>>(refused);
        }

        return Task.FromResult<Result<OperationStarted>>(operations.Add(explorer.Delete(request.Paths, new DeleteOptions { ToTrash = request.ToTrash })));
    }
}
