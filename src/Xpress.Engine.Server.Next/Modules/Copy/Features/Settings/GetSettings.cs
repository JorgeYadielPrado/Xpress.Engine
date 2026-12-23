using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Settings;

/// <summary>Los ajustes de copiar.</summary>
internal sealed class GetSettings : IEndpoint
{
    public void Map(IEndpointRouteBuilder api) => api.MapGet("/settings", HandleAsync)
        .WithName("getSettings").WithSummary("The settings.");

    private static Task<Result<SettingsView>> HandleAsync(SettingsStore settings)
    {
        return Task.FromResult<Result<SettingsView>>(SettingsView.Of(settings));
    }
}
