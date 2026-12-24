using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Drops;

/// <summary>Una tirada, tal como se pidió: se puede repetir.</summary>
/// <param name="Targets">A dónde: por su dispositivo, que la próxima vez será otro destino.</param>
/// <param name="Moved">Fue mover: el origen ya no está.</param>
internal sealed record RecentDrop(
    string Id, DateTime At, IReadOnlyList<string> Paths, IReadOnlyList<RecentTarget> Targets, CopyMode Mode, bool OnlyFiles, bool Moved,
    StructureMode? Structure = null, string? CustomFolder = null, string? Into = null);

/// <param name="Name">Cómo se llamaba.</param>
/// <param name="Device">El id del dispositivo, si lo es.</param>
internal sealed record RecentTarget(string Name, string? Device = null);

/// <summary>Las últimas tiradas, primero la más nueva. Lo mismo tirado otra vez sube arriba en vez de repetirse.</summary>
internal sealed class RecentDrops(CopyFolders folders, IOptions<JsonOptions> json, CopyEngine engine, SeenDevices devices, ILogger<RecentDrops> log)
{
    private const int _most = 50;

    private readonly JsonStore<List<RecentDrop>> _all = new(folders.Recent, json.Value.SerializerOptions, saved => saved ?? []);

    public IReadOnlyList<RecentDrop> All => _all.Current;

    /// <summary>Si no se puede guardar, la copia sigue igual.</summary>
    public async Task NoteAsync(CopyRequest drop)
    {
        var targets = (await engine.SnapshotAsync()).Targets.Where(t => drop.Targets.Contains(t.Id.Value))
            .Select(t => new RecentTarget(t.Alias ?? DeviceLabels.NameIn(t.Labels, t.Root), devices.At(t.Root)?.Info.Id)).ToList();
        var recent = new RecentDrop(
            Guid.NewGuid().ToString("N"), DateTime.UtcNow, drop.Paths, targets, drop.Mode, drop.OnlyFiles, drop.Move is not null, drop.Structure, drop.CustomFolder, drop.Into);
        try
        {
            await _all.ChangeAsync(all => [recent, .. all.Where(r => !Same(r, recent)).Take(_most - 1)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.LogWarning(e, "Recent"); }
    }

    /// <summary>False: no estaba.</summary>
    public async Task<bool> RemoveAsync(string id)
    {
        var before = All.Count;
        return (await _all.ChangeAsync(all => all.Exists(r => r.Id == id) ? [.. all.Where(r => r.Id != id)] : all)).Count < before;
    }

    private static bool Same(RecentDrop a, RecentDrop b) => a.Paths.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b.Paths);
}
