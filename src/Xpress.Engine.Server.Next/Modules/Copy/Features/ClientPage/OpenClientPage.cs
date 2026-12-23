using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;

/// <summary>La abre en el navegador de este equipo, por la red, como la verá un cliente. Apagada, la enciende.</summary>
internal sealed class OpenClientPage : IEndpoint
{
    /// <param name="Address">Una de las suyas; sin ella, la mejor.</param>
    internal sealed record Request(string? Address = null);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/client-page/open", HandleAsync)
        .WithName("openClientPage").WithSummary("Opens the customer page in this computer, turning it on if needed.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result<ClientPageView>> HandleAsync(Request request, ClientPageServer page, CopyErrors errors)
    {
        var addresses = page.View.Addresses;
        if (request.Address is { } asked && !addresses.Contains(asked)) return errors.ClientPageAddressUnknown;
        await page.TurnOnAsync();
        if (page.Problem is { } problem) return problem;
        Desktop.Open($"http://{request.Address ?? addresses.FirstOrDefault() ?? "127.0.0.1"}:{page.View.Port}/");
        return page.View;
    }
}
