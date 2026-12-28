using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Modules.Copy.Shared.Drops;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Recent;

/// <summary>Las últimas tiradas, primero la más nueva. Repetir una es pedirla otra vez.</summary>
internal sealed class ListRecent : IEndpoint
{
    /// <param name="Drop">Como se pidió.</param>
    /// <param name="Targets">Los destinos que son ahora sus dispositivos, los que lo sean.</param>
    /// <param name="IsAvailable">Todo lo que se tiró sigue ahí; si es de un celular, que esté conectado.</param>
    internal sealed record Response(RecentDrop Drop, IReadOnlyList<int> Targets, bool IsAvailable);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/recent", HandleAsync)
        .WithName("listRecent").WithSummary("The latest drops, newest first.");

    private static async Task<Result<List<Response>>> HandleAsync(RecentDrops recent, SeenDevices devices, CopyEngine engine)
    {
        var targets = (await engine.SnapshotAsync()).Targets;
        var here = devices.Now.Where(d => d.TargetIn(targets) is not null).ToDictionary(d => d.Info.Id, d => d.TargetIn(targets)!.Id.Value);
        // Mirar si están puede tardar: un disco dormido o de red.
        return await Task.Run(() => recent.All.Select(r => new Response(
            r, [.. r.Targets.Where(t => t.Device is not null && here.ContainsKey(t.Device)).Select(t => here[t.Device!])], r.Paths.All(IsThere))).ToList());

        // A un celular no se le pregunta por cada cosa: puede estar copiando. Basta con que esté.
        bool IsThere(string path) => DevicePath.IsAddress(path) ? devices.At(path) is not null : Path.Exists(path);
    }
}
