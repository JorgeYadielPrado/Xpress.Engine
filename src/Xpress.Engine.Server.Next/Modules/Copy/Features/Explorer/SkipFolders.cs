using Xpress.Engine.Explorer;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Explorer;

/// <summary>Unas carpetas pasan a saltarse en todos los dispositivos de su tipo, o vuelven. Es la lista de los ajustes.</summary>
internal sealed class SkipFolders : IEndpoint
{
    internal sealed record Request(IReadOnlyList<string> Paths, bool Skip);

    public void Map(IEndpointRouteBuilder api) => api.MapPost("/explorer/skip", HandleAsync)
        .WithName("skipFolders").WithSummary("Adds folders to the ones skipped on every device of their kind, or takes them out.")
        .Fails(StatusCodes.Status400BadRequest, StatusCodes.Status409Conflict);

    private static async Task<Result> HandleAsync(Request request, FileExplorer explorer, SettingsStore settings)
    {
        var folders = request.Paths.Select(FilePath.Full).GroupBy(explorer.DeviceOf, p => p).ToList();
        var now = await settings.ChangeAsync(all => all with { Explorer = folders.Aggregate(all.Explorer, (view, of) => view.WithSkip(of.Key.Type, [.. of.Select(p => InsideOf(of.Key.Root, p))], request.Skip)) });
        await now.Explorer.ApplyAsync(explorer);
        return Result.Done;
    }
    /// <summary>Como se escribe en los ajustes: desde la raíz del dispositivo y con «/».</summary>
    private static string InsideOf(string root, string path) => FilePath.Below(root, path).Replace('\\', '/');
}
