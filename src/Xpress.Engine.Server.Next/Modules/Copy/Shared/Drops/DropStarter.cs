using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Drops;

/// <summary>Se sigue por su id.</summary>
internal sealed record CopyStarted(long Id);

/// <summary>Empieza una tirada, venga de la ventana, de un favorito o de la shell.</summary>
internal sealed class DropStarter(CopyEngine engine, TargetFinder targets, DropRules rules, RunningCopies running, RecentDrops recent)
{
    public async Task<Result<CopyStarted>> StartAsync(CopyRequest request)
    {
        var to = await targets.FindAsync(request.Targets);
        if (!to.Ok) return to.Error;
        var copy = engine.Copy(request.Paths, to.Data, await rules.OptionsAsync(request));
        running.Add(copy);
        await recent.NoteAsync(request);
        return new CopyStarted(copy.Id.Value);
    }
}
