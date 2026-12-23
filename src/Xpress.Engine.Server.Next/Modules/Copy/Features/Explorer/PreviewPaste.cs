using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Explorer;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Lo que ya tiene allí a otro con su nombre: para preguntar antes qué se hace.</summary>
internal sealed class PreviewPaste : IEndpoint
{
    internal sealed record Request(IReadOnlyList<string> Paths, string Folder);

    /// <param name="There">Lo que hay.</param>
    internal sealed record Response(EntryView Source, EntryView There);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/paste/preview", HandleAsync)
        .WithName("previewPaste").WithSummary("What already has another one with its name in that folder.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<List<Response>>> HandleAsync(Request request, FileExplorer explorer)
    {
        var clashes = await explorer.ClashesAsync(request.Paths, request.Folder);
        return clashes.Select(c => new Response(EntryView.Of(c.Source), EntryView.Of(c.There))).ToList();
    }
}
