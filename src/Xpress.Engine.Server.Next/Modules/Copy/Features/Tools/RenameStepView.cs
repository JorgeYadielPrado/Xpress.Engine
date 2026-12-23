using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Tools;

/// <param name="NewName">El nombre nuevo, con extensión. Se puede corregir a mano.</param>
/// <param name="Problem">Por qué no se puede; no viene si se puede.</param>
internal sealed record RenameStepView(string Path, string NewName, string? Problem = null)
{
    public RenameStep ToStep() => new(Path, NewName, Problem);
}
