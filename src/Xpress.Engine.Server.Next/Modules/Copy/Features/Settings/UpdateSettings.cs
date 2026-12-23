using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Settings;

/// <summary>Cambia los ajustes que vengan; los que no, se quedan como están, y uno a <c>null</c> vuelve a su valor de serie.</summary>
internal sealed class UpdateSettings : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapPatch("/settings", HandleAsync)
        .WithName("updateSettings").WithSummary("Changes only the settings sent; a null goes back to its default.")
        .Fails(StatusCodes.Status400BadRequest);

    private static async Task<Result<SettingsView>> HandleAsync(Changes<CopySettings> changes, SettingsStore settings, CopyEngine engine)
    {
        var now = await settings.ChangeAsync(changes);
        await now.ApplyAsync(engine);
        return SettingsView.Of(settings);
    }
}
