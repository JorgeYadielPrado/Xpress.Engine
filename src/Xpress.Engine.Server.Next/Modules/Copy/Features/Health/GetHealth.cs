using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Health;

/// <summary>Si el motor va bien por dentro. Con fallos sigue copiando: son algo que arreglar en él.</summary>
internal sealed class GetHealth : IEndpoint
{
    /// <param name="Faults">Cuántos fallos propios desde que arrancó; no los de los ficheros.</param>
    /// <param name="Last">El último, tal como lo dijo el sistema.</param>
    /// <param name="ProcessMemory">La RAM que ocupa el servidor, en bytes.</param>
    internal sealed record Response(int Faults, string? Last, DateTimeOffset? LastAt, long ProcessMemory);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/health", HandleAsync)
        .WithName("getHealth").WithSummary("Whether the engine itself is fine.");

    private static async Task<Result<Response>> HandleAsync(CopyEngine engine)
    {
        var health = (await engine.SnapshotAsync()).Health;
        return new Response(health.Faults, health.Last, health.At, Environment.WorkingSet);
    }
}
