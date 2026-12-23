using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.ClientPage;

/// <summary>Cómo está la página para los clientes y dónde se abre.</summary>
internal sealed class GetClientPage : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/client-page", HandleAsync)
        .WithName("getClientPage").WithSummary("The page where customers follow the copy.");

    private static Task<Result<ClientPageView>> HandleAsync(ClientPageServer page)
    {
        return Task.FromResult<Result<ClientPageView>>(page.View);
    }
}
