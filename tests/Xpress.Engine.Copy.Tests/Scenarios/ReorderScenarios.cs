using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>
/// El usuario ordena la lista de un destino aislado, y se copia en ese orden.
/// </summary>
public sealed class ReorderScenarios
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(60);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(CopyTarget Target, CopyJob Job)> QueuedAsync(CopyEngine engine, TempDir src, TempDir dst, ReadMode read = ReadMode.Isolated)
    {
        for (var i = 0; i < 6; i++)
        {
            src.File($"{i}.bin", 50_000 + i, seed: i);
        }

        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { Read = read });
        target.Pause();
        var job = engine.Copy([.. Enumerable.Range(0, 6).Select(i => Path.Combine(src.Path, $"{i}.bin"))], [target]);
        while (await target.WorkCountAsync() < 6)
        {
            await Task.Delay(5, Ct);
        }

        return (target, job);
    }

    private static async Task<string> ListAsync(CopyTarget target) => string.Concat((await target.WorkAsync()).Select(w => w.Path[0]));

    private static async Task<TransferId[]> IdsAsync(CopyTarget target, string names)
    {
        var work = await target.WorkAsync();
        return [.. names.Select(n => work.Single(w => w.Path[0] == n).Id)];
    }

    private static async Task<string> CopiedAsync(CopyJob job)
    {
        var order = new ConcurrentQueue<char>();
        await foreach (var e in job.ReadEventsAsync(Ct))
        {
            if (e is FileCompleted done)
            {
                order.Enqueue(Path.GetFileName(done.Transfer.DestinationPath)[0]);
            }
        }

        return string.Concat(order);
    }

    [Fact]
    public async Task Files_go_where_the_user_puts_them_and_are_copied_in_that_order()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create();
        var (target, job) = await QueuedAsync(engine, src, dst);
        var id = await IdsAsync(target, "012345");

        Assert.True(await target.MoveInWorkAsync([id[4]], before: id[1]));          // uno, delante de otro
        Assert.Equal("041235", await ListAsync(target));
        Assert.True(await target.MoveInWorkAsync([id[0], id[4]]));                  // dos, al final
        Assert.Equal("123504", await ListAsync(target));
        Assert.True(await target.MoveInWorkAsync([id[5], id[1]], before: id[1]));   // juntos y en el orden dado, aunque uno sea el sitio
        Assert.Equal("512304", await ListAsync(target));
        Assert.True(await target.CopyFirstAsync(id[3]));
        Assert.Equal("351204", await ListAsync(target));
        Assert.True(await target.MoveInWorkAsync([id[0]], before: id[3]));          // también delante de lo pedido primero
        Assert.Equal("035124", await ListAsync(target));

        target.Resume();
        Assert.Equal("035124", await CopiedAsync(job).WaitAsync(_timeout, Ct));
        Assert.Equal("035124", await ListAsync(target));
        Assert.False(await target.MoveInWorkAsync([id[1]]));                        // ya copiado
    }

    [Fact]
    public async Task What_comes_later_goes_behind_and_the_order_survives_the_session()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        SavedSession saved;
        await using (var engine = CopyEngine.Create())
        {
            var (target, _) = await QueuedAsync(engine, src, dst);
            var id = await IdsAsync(target, "05");
            Assert.True(await target.MoveInWorkAsync([id[1]], before: id[0]));
            engine.Copy([src.File("6.bin", 50_006, seed: 6)], [target]);
            while (await target.WorkCountAsync() < 7)
            {
                await Task.Delay(5, Ct);
            }

            Assert.Equal("5012346", await ListAsync(target));
            saved = (await engine.SessionAsync())!;
        }
        await using var again = CopyEngine.Create();
        Assert.Equal("5012346", await CopiedAsync((await again.RestoreAsync(saved))[0]).WaitAsync(_timeout, Ct));
    }

    // En uno compartido elige el lector: la lista no se ordena a mano, y no se rompe nada por pedirlo.
    [Fact]
    public async Task A_shared_one_is_not_ordered_by_hand()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create();
        var (target, job) = await QueuedAsync(engine, src, dst, ReadMode.Shared);
        var id = await IdsAsync(target, "05");
        Assert.False(await target.MoveInWorkAsync([id[1]], before: id[0]));
        Assert.Equal("012345", await ListAsync(target));
        target.Resume();
        Assert.Equal(6, (await job.Completion.WaitAsync(_timeout, Ct)).Completed);
    }
}
