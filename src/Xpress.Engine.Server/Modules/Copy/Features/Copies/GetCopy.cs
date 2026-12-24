using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Copy.Features.Copies;

/// <summary>Cómo va una copia, y cómo acabó.</summary>
internal sealed class GetCopy : IEndpoint
{
    /// <param name="FilesDone">Los que ya acabaron, bien o mal.</param>
    /// <param name="IsPlanned">Ya se sabe cuánto hay que copiar.</param>
    /// <param name="Result">Cómo acabó; no viene mientras copia.</param>
    internal sealed record Response(long Id, int Files, long Bytes, int FilesDone, long BytesDone, double Percent, bool IsPlanned, Ending? Result);

    internal sealed record Ending(int Completed, int Skipped, int Failed, int Cancelled, int NoRoom);

    public void Map(IEndpointRouteBuilder api) => api.MapGet("/copies/{id:long}", HandleAsync)
        .WithName("getCopy").WithSummary("How a copy is going, and how it ended.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Result<Response>> HandleAsync(long id, RunningCopies running)
    {
        var copy = running.Find(id);
        if (!copy.Ok)
        {
            return copy.Error;
        }

        var now = await copy.Data.ProgressAsync();
        var result = now.IsFinished ? EndingOf(await copy.Data.Completion) : null;
        return new Response(id, now.Files, now.Bytes, now.FilesSettled, now.BytesSettled + now.Writing, now.Percent, now.IsPlanned, result);
    }

    private static Ending EndingOf(JobResult r) => new(r.Completed, r.Skipped, r.Failed, r.Cancelled, r.NoRoom);
}
