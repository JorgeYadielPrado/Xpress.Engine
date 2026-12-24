using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Un disco deja de ayudar a leer. Lo que ya lee, termina.</summary>
internal sealed class RemoveHelper : IEndpoint
{
    /// <param name="Removed">No, si no ayudaba.</param>
    internal sealed record Response(bool Removed);

    public void Map(IEndpointRouteBuilder api) => api.MapDelete("/readers/{id:guid}/helpers", HandleAsync)
        .WithName("removeHelper").WithSummary("A disk stops helping to read.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(Guid id, string volume, ReaderFinder readers)
    {
        var reader = await readers.FindAsync(id);
        if (!reader.Ok)
        {
            return reader.Error;
        }

        return new Response(await reader.Data.RemoveHelperAsync(volume));
    }
}
