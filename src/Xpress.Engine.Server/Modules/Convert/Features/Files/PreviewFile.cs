using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Features.Files;

/// <summary>Un fotograma tal como quedará, con la marca y la letra de los subtítulos.</summary>
internal sealed class PreviewFile : IEndpoint
{
    /// <param name="Second">En qué momento; sin él, hacia el principio.</param>
    /// <param name="Sample">El texto con el que enseñar la letra; sin él, sin subtítulos.</param>
    internal sealed record Request(string Source, ConvertProfile Profile, double? Second = null, string? Sample = null);

    /// <param name="Image">Una dirección «data:» que se pone tal cual en una imagen.</param>
    internal sealed record Response(string Image);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/preview", HandleAsync)
        .WithName("previewConversion").WithSummary("One frame just as it will come out, with the watermark and the subtitle style.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<Response>> HandleAsync(Request request, ConvertEngine engine, ConvertErrors errors, CancellationToken cancel)
    {
        if (!Path.IsPathFullyQualified(request.Source))
        {
            return errors.Invalid("source");
        }

        if (request.Second is < 0)
        {
            return errors.Invalid("second");
        }

        if (errors.Check(request.Profile) is { } wrong)
        {
            return wrong;
        }

        var made = await engine.PreviewAsync(request.Source, request.Profile, request.Second, request.Sample, cancel);
        if (made.Image is not { } image)
        {
            return errors.Of(made.Problem!.Value);
        }

        return new Response($"data:image/jpeg;base64,{System.Convert.ToBase64String(image)}");
    }
}
