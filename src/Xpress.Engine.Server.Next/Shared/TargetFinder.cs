using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Del id de un destino, a él. El único que decide si un destino existe.</summary>
internal sealed class TargetFinder(CopyEngine engine)
{
    public async Task<CopyTarget> FindAsync(int id) => (await FindAsync([id]))[0];

    /// <summary>Todos o ninguno: si falta uno, la petición falla entera.</summary>
    public async Task<IReadOnlyList<CopyTarget>> FindAsync(IReadOnlyList<int> ids)
    {
        var known = (await engine.TargetsAsync()).ToDictionary(t => t.Id.Value);
        return [.. ids.Distinct().Select(id => known.GetValueOrDefault(id) ?? throw new NotFoundException(ErrorCode.TargetNotFound))];
    }
}
