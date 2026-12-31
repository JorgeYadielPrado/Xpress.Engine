using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared.Computers;
using Xpress.Engine.Server.Modules.Copy.Shared.Devices;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Drops;

/// <summary>Se sigue por su id.</summary>
internal sealed record CopyStarted(long Id);

/// <summary>Empieza una tirada, venga de la ventana, de un favorito o de la shell. De donde no se deja mover, no se mueve.</summary>
internal sealed class DropStarter(CopyEngine engine, TargetFinder targets, DropRules rules, SeenDevices devices, RunningCopies running, RecentDrops recent)
{
    public async Task<Result<CopyStarted>> StartAsync(CopyRequest request)
    {
        if (request.Move is not null && devices.RefusesMove(request.Paths) is { } refused)
        {
            return refused;
        }

        var to = await targets.FindAsync(request.Targets);
        if (!to.Ok)
        {
            return to.Error;
        }

        var copy = engine.Copy(request.Paths, to.Data, await rules.OptionsAsync(request));
        running.Add(copy, moving: request.Move is null ? null : request.Paths);
        if (!request.Paths.Any(ComputerSources.Has))
        {
            await recent.NoteAsync(request);   // lo de otro equipo no se puede repetir: ya no dejará leerlo
        }

        return new CopyStarted(copy.Id.Value);
    }
}
