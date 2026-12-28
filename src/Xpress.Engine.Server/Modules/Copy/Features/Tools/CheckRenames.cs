using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Cuáles de unos nombres ya decididos no se puede poner y por qué. No cambia nada.</summary>
internal sealed class CheckRenames : IEndpoint
{
    /// <param name="Steps">Una lista a mano, o la que hizo otro programa con sus reglas.</param>
    internal sealed record Request(IReadOnlyList<RenameStepView> Steps);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/tools/rename/check", HandleAsync)
        .WithName("checkRenames").WithSummary("Which of some names already decided cannot be used, and why, without changing them.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<RenameStepView>>> HandleAsync(Request request, FileExplorer explorer) =>
        (await explorer.Tools.CheckRenameAsync([.. request.Steps.Select(s => s.ToStep())])).Select(s => new RenameStepView(s.Path, s.NewName, s.Problem)).ToList();
}
