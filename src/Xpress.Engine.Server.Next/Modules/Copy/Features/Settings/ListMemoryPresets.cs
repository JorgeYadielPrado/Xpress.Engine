using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Settings;

/// <summary>Los niveles de memoria, resueltos para este equipo.</summary>
internal sealed class ListMemoryPresets : IEndpoint
{
    /// <param name="MachineRam">La RAM del equipo.</param>
    /// <param name="Recommended">El que le va a este equipo. Solo se recomienda.</param>
    internal sealed record Response(long MachineRam, MemoryPreset Recommended, IReadOnlyList<Level> Presets);

    /// <summary>Lo mismo que se puede poner a mano, en bytes.</summary>
    internal sealed record Level(MemoryPreset Preset, MemoryMode Mode, long SharedRam, long ProcessRam, long ExtraRam, long KeepFreeRam, bool LimitRam);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/settings/memory-presets", HandleAsync)
        .WithName("listMemoryPresets").WithSummary("The memory levels, worked out for this computer.");

    private static Task<Result<Response>> HandleAsync(SettingsStore settings)
    {
        var ram = MemoryPresets.MachineRam();
        var presets = MemoryPresets.All.Select(p => MemoryPresets.For(p, ram, settings.Current.Files.SharedChunk)).OfType<MemoryProfile>()
            .Select(p => new Level(p.Preset, p.Mode, p.SharedRam, p.ProcessRam, p.ExtraRam, p.KeepFreeRam, p.LimitRam));
        return Task.FromResult<Result<Response>>(new Response(ram, MemoryPresets.Recommend(ram), [.. presets]));
    }
}
