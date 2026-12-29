using Xpress.Engine.Convert;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Drafts;

/// <summary>Devuelve ficheros a lo que se prepara, con lo que tenían elegido.</summary>
internal sealed class PutBackDrafts : IEndpoint
{
    /// <param name="Relative">Como vino al encontrarlo.</param>
    internal sealed record File(string Source, string Relative, long Length, DraftChoice Choice);

    internal sealed record Request(IReadOnlyList<File> Files);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/drafts/back", HandleAsync)
        .WithName("putBackDrafts").WithSummary("Puts files back on the list being prepared, with what had been chosen for each one.")
        .Fails(StatusCodes.Status400BadRequest);

    private static Task<Result> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors)
    {
        if (request.Files.Any(file => !Path.IsPathFullyQualified(file.Source)))
        {
            return Task.FromResult<Result>(errors.Invalid("files"));
        }

        engine.Drafts.Add(request.Files.Select(file => (new FoundFile(file.Source, file.Relative, file.Length), file.Choice)));
        return Task.FromResult(Result.Done);
    }
}
