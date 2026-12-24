using Xpress.Engine.Convert;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Convert.Features.Tools;

/// <summary>Los formatos que salen y qué admite cada uno.</summary>
internal sealed class ListFormats : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/formats", HandleAsync)
        .WithName("listConvertFormats").WithSummary("The formats that can come out and the codecs each one takes, its usual one first.");

    private static Task<Result<List<FormatInfo>>> HandleAsync()
    {
        return Task.FromResult<Result<List<FormatInfo>>>(ConvertEngine.Formats.ToList());
    }
}
