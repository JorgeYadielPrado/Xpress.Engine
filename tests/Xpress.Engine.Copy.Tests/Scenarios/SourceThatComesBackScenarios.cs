using Xpress.Engine.Copy.Tests.Phones;

namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// Un origen que no es una carpeta y que, si se va, vuelve (otro equipo): se le espera como a un disco, sin gastar intentos, a mitad de un
/// fichero y también si aún no se había recorrido.
/// </summary>
public sealed class SourceThatComesBackScenarios
{
    private const string _show = "computer://pc/C/Show";

    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (CopyEngine Engine, FakeMtpDriver Computer) World()
    {
        var engine = PhoneKit.NewEngine();
        var computer = new FakeMtpDriver(root: "computer://pc/C") { Can = new() { OneThingAtATime = true, ComesBack = true } };
        for (var i = 0; i < 4; i++)
        {
            var data = new byte[600_000];
            new Random(i).NextBytes(data);
            computer.Put($"Show/{i}.bin", data);
        }

        engine.Connect(computer);
        return (engine, computer);
    }

    private static async Task IsAwayAsync(CopyEngine engine)
    {
        while (!(await engine.SnapshotAsync()).Readers.Any(r => r.State == ReaderState.Away))
        {
            await Task.Delay(10, Ct);
        }
    }

    [Theory]
    [InlineData(true)]    // a mitad de un fichero
    [InlineData(false)]   // antes de recorrerlo
    public async Task It_is_waited_for_without_spending_attempts(bool midFile)
    {
        using var dst = new TempDir("dst");
        var (engine, computer) = World();
        await using var _ = engine;
        var log = PhoneKit.Log(engine);
        if (midFile)
        {
            computer.BeforeRead = (_, at) =>
            {
                if (at >= 128 * 1024)
                {
                    computer.BeforeRead = null;
                    computer.Unplug();
                }
            };
        }
        else
        {
            computer.Unplug();
        }

        var job = engine.Copy([_show], [await engine.AddTargetAsync(dst.Path)], new CopyOptions { Retries = 0 });
        await IsAwayAsync(engine).WaitAsync(_timeout, Ct);
        Assert.False(job.Completion.IsCompleted);
        computer.Plug();

        var result = await job.Ends();
        Assert.Equal((4, 0), (result.Completed, result.Failed));
        Assert.Empty(log.OfType<FileRetrying>());
        Assert.Equal(4, Assertions.Files(dst.Path).Count);
        Assertions.NoPartials(dst.Path);
        Assert.Empty(computer.Violations);
    }

    [Fact]
    public async Task Cancelling_while_it_is_away_ends_at_once()
    {
        using var dst = new TempDir("dst");
        var (engine, computer) = World();
        await using var _ = engine;
        computer.Unplug();
        var job = engine.Copy([_show], [await engine.AddTargetAsync(dst.Path)]);
        await IsAwayAsync(engine).WaitAsync(_timeout, Ct);
        job.Cancel();
        await job.Completion.WaitAsync(_timeout, Ct);
        Assert.Empty(Assertions.Files(dst.Path));
    }
}
