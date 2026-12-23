using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Del id de un destino, a él. El único que decide si un destino existe.</summary>
internal sealed class TargetFinder(CopyEngine engine, ServerTexts texts)
{
    public async Task<Result<CopyTarget>> FindAsync(int id)
    {
        var found = await FindAsync([id]);
        return found.Ok ? found.Data[0] : found.Error;
    }

    /// <summary>Todos o ninguno: si falta uno, no vale ninguno.</summary>
    public async Task<Result<List<CopyTarget>>> FindAsync(IReadOnlyList<int> ids)
    {
        var found = (await engine.TargetsAsync()).Where(t => ids.Contains(t.Id.Value)).ToList();
        return found.Count == ids.Distinct().Count() ? found : texts.Error(ErrorCode.TargetNotFound);
    }
}
