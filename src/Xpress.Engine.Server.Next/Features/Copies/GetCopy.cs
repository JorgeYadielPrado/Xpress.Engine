using Microsoft.AspNetCore.Http.HttpResults;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Copies;

/// <summary>Cómo va una copia, y cómo acabó.</summary>
internal static class GetCopy
{
    /// <param name="FilesDone">Los que ya acabaron, bien o mal.</param>
    /// <param name="IsPlanned">Ya se sabe cuánto hay que copiar.</param>
    /// <param name="Result">Cómo acabó; no viene mientras copia.</param>
    internal sealed record Response(long Id, int Files, long Bytes, int FilesDone, long BytesDone, double Percent, bool IsPlanned, Ending? Result);

    internal sealed record Ending(int Completed, int Skipped, int Failed, int Cancelled, int NoRoom);

    public static void Map(RouteGroupBuilder copies) => copies.MapGet("/{id:long}", HandleAsync)
        .WithName("getCopy").WithSummary("How a copy is going, and how it ended.")
        .Fails(StatusCodes.Status404NotFound);

    private static async Task<Ok<Response>> HandleAsync(long id, RunningCopies running)
    {
        var copy = running.Find(id);
        var now = await copy.ProgressAsync();
        var result = now.IsFinished ? EndingOf(await copy.Completion) : null;
        return TypedResults.Ok(new Response(id, now.Files, now.Bytes, now.FilesSettled, now.BytesSettled + now.Writing, now.Percent, now.IsPlanned, result));
    }

    private static Ending EndingOf(JobResult r) => new(r.Completed, r.Skipped, r.Failed, r.Cancelled, r.NoRoom);
}
