using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Drops;

/// <summary>Con qué opciones se hace lo que se pide: cada destino, con la estructura de su tipo.</summary>
internal sealed class DropRules(CopyEngine engine, SettingsStore settings, SeenDevices devices)
{
    public async Task<CopyOptions> OptionsAsync(CopyRequest request)
    {
        var structures = request.Structure is not null ? []
            : (await engine.SnapshotAsync()).Targets.ToDictionary(t => t.Id, t => settings.Current.Structure.For(DeviceLabels.KindIn(t.Labels) ?? devices.KindAt(t.Root), request.Into));
        var files = settings.Current.Files;
        return new CopyOptions
        {
            Mode = request.Mode,
            Structure = new Structure(request.Structure ?? StructureMode.NoStructure, request.CustomFolder).Within(request.Into),
            StructureOf = structures.GetValueOrDefault,
            OnlyFiles = request.OnlyFiles,
            SkipIdentical = files.SkipIdentical,
            Conflicts = files.Conflicts,
            Repeats = files.Repeats,
            Move = request.Move is { } removal ? new MoveOptions { Removal = removal } : null,
        };
    }
}
