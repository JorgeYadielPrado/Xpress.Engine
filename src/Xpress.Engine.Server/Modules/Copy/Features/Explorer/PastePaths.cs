using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Explorer;

/// <summary>Copia o mueve cosas a unas carpetas por detrás, aunque no sean destinos. De donde no se deja mover, solo copia.</summary>
internal sealed class PastePaths : IEndpoint
{
    /// <param name="Folders">A cuáles: pueden ser de discos distintos.</param>
    /// <param name="Move">Mover en vez de copiar.</param>
    /// <param name="Existing">Qué se hace si ya hay algo con ese nombre.</param>
    internal sealed record Request(IReadOnlyList<string> Paths, IReadOnlyList<string> Folders, bool Move = false, Existing Existing = Existing.KeepBoth);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/paste", HandleAsync)
        .WithName("pastePaths").WithSummary("Copies or moves paths to some folders in the background.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static Task<Result<OperationStarted>> HandleAsync(Request request, FileExplorer explorer, SeenDevices devices, RunningOperations operations)
    {
        if (request.Move && devices.RefusesMove(request.Paths) is { } refused)
        {
            return Task.FromResult<Result<OperationStarted>>(refused);
        }

        return Task.FromResult<Result<OperationStarted>>(operations.Add(explorer.Paste(request.Paths, request.Folders, new PasteOptions { Move = request.Move, Existing = request.Existing })));
    }
}
