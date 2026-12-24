using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Modules.Copy.Shared.Operations;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Tools;

/// <summary>Las sumas calculadas.</summary>
internal sealed class GetChecksums : IEndpoint
{
    /// <param name="Text">Como las guardan los demás programas, para un fichero que esté en la carpeta pedida.</param>
    internal sealed record Response(IReadOnlyList<Sum> Sums, string? Text);

    /// <param name="Value">No viene si no se pudo leer.</param>
    internal sealed record Sum(string Path, string? Value, string? Problem);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/tools/checksums/{id:long}", HandleAsync)
        .WithName("getChecksums").WithSummary("The calculated checksums.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(long id, string? folder, RunningOperations operations)
    {
        var found = await operations.FoundAsync<IReadOnlyList<Checksum>>(id);
        if (!found.Ok)
        {
            return found.Error;
        }

        return new Response([.. found.Data.Select(s => new Sum(s.Path, s.Value, s.Problem))], folder is null ? null : FileTools.ChecksumText(found.Data, folder));
    }
}
