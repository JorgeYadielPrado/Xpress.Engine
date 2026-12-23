using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Targets;

/// <summary>Añade una carpeta o un disco como destino. Si ya lo era, es el mismo.</summary>
internal sealed class AddTarget : IEndpoint
{
    internal sealed record Request(string Path);

    internal sealed record Response(int Id);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/targets", HandleAsync)
        .WithName("addTarget").WithSummary("Adds a folder or a disk as a target.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status503ServiceUnavailable);

    private static async Task<Result<Response>> HandleAsync(Request request, CopyEngine engine, SettingsStore settings) =>
        new Response((await engine.AddTargetAsync(request.Path, settings.Current.ForTarget())).Id.Value);
}
