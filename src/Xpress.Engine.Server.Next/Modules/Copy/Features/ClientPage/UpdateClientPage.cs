using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;

/// <summary>La enciende, la apaga, o cambia lo que enseña.</summary>
internal sealed class UpdateClientPage : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPatch("/client-page", HandleAsync)
        .WithName("updateClientPage").WithSummary("Turns the customer page on or off, or changes what it shows.")
        .Fails(StatusCodes.Status400BadRequest);

    private static async Task<Result<ClientPageView>> HandleAsync(Changes<ClientPageSettings> changes, ClientPageServer page)
    {
        await page.ChangeAsync(changes);
        return page.View;
    }
}
