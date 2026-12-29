using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Progress;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Un fichero a medias que sigue y se vuelve a parar antes de saber cómo está su origen.</summary>
public sealed class LaneWritingTests
{
    [Theory]
    [InlineData(false)]   // el origen no contesta
    [InlineData(true)]    // contesta, y es otro
    public async Task Paused_again_it_keeps_the_source_it_began_with(bool changed)
    {
        using var dir = new TempDir();
        var (id, target) = (new TransferId(1), new TargetId(1));
        var work = new BackgroundWork((_, _) => { });
        var inbox = new Inbox();
        var tokens = new WriteTokens(work, CancellationToken.None);
        var kept = new KeptParts(work, inbox);
        var io = new PipelineContext(inbox, new TargetChains(work, inbox, TimeSpan.FromSeconds(30), TimeProvider.System), tokens, kept, null, null!,
            new IoGuard(TimeSpan.FromSeconds(30), TimeProvider.System, work, CancellationToken.None), Disks.Everywhere(), null!, new WriteMeter(TimeProvider.System), CancellationToken.None);
        var destination = Path.Combine(dir.Path, "a.bin");
        var began = new Stamp(100, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var writing = new FileWriting(io, new FileAddress(id, target, dir.Path, destination), 100);
        await writing.StartAsync(WriteMode.Buffered, began.LastWriteUtc);
        await writing.WriteAsync(new byte[40], 0, CancellationToken.None);
        kept.Keep(id, new KeptPart(writing, began));

        var lane = new Lane(new LaneSpec(id, target, dir.Path, destination, 1, From: 40), new TargetLine(), tokens.Open(id, target));
        tokens.MakeWay(target, keep: true);
        Assert.True(lane.Token.IsCancellationRequested);
        if (changed)
        {
            lane.Opened(new Stamp(100, began.LastWriteUtc.AddDays(1)));
        }

        var run = new LaneWriting(io).RunAsync(lane, "/d/a.bin", 100);
        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(began, kept.Take(id)?.Source);
        lane.Close(default, null);
        await writing.QuitAsync();
    }
}
