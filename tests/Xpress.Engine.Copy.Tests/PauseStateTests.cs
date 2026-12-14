using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy.Tests;

/// <summary>
/// La tabla de estados de la pausa de un destino (<see cref="TargetPause"/>), sin copiar nada: cada
/// combinación de pausa «ya», «entre ficheros» y general, y lo que contesta a cada pregunta.
/// </summary>
public sealed class PauseStateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static void Is(TargetPause p, bool canStart, bool mustStop, bool holding, bool byItself)
    {
        Assert.Equal(canStart, p.CanStartFile);
        Assert.Equal(mustStop, p.MustStop);
        Assert.Equal(holding, p.Holding);
        Assert.Equal(byItself, p.ByItself);
        Assert.Equal(mustStop || holding, p.ShownPaused);
        Assert.Equal(mustStop, !p.WaitAsync(Ct).IsCompleted);
    }

    [Fact]
    public void Running_can_start_and_never_stops()
    {
        var p = new TargetPause(enginePaused: false);
        Is(p, canStart: true, mustStop: false, holding: false, byItself: false);
        Assert.False(p.CountsAsPaused(connected: true, running: true));
        Assert.True(p.CountsAsPaused(connected: false, running: false));
        Assert.False(p.ShownPausing(running: true));
    }

    [Fact]
    public async Task Pausing_now_closes_the_gate_and_wakes_waiters()
    {
        var p = new TargetPause(false);
        var token = p.StoppedToken;
        p.PauseNow();
        Assert.True(token.IsCancellationRequested);
        Is(p, canStart: false, mustStop: true, holding: false, byItself: true);
        Assert.True(p.CountsAsPaused(true, running: true));

        var waiting = p.WaitAsync(Ct);
        Assert.True(p.Resume());   // vuelve a poder empezar: hay que dar un empujón
        await waiting.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Is(p, true, false, false, false);
        Assert.False(p.StoppedToken.IsCancellationRequested);
    }

    [Fact]
    public void Pausing_at_the_next_file_finishes_what_is_running_and_starts_nothing()
    {
        var p = new TargetPause(false);
        var token = p.StoppedToken;
        p.PauseAtNextFile();
        Assert.False(token.IsCancellationRequested);   // lo que está en curso sigue
        Is(p, canStart: false, mustStop: false, holding: true, byItself: true);
        Assert.True(p.ShownPausing(running: true));
        Assert.False(p.ShownPausing(running: false));
        Assert.False(p.CountsAsPaused(true, running: true));   // terminar lo que tenía es copiar
        Assert.True(p.CountsAsPaused(true, running: false));
        Assert.True(p.Resume());
        Is(p, true, false, false, false);
    }

    [Fact]
    public void Now_wins_over_next_file_in_either_order()
    {
        var p = new TargetPause(false);
        p.PauseNow();
        p.PauseAtNextFile();
        Is(p, false, true, false, true);

        var q = new TargetPause(false);
        q.PauseAtNextFile();
        q.PauseNow();
        Is(q, false, true, false, true);
        Assert.False(q.ShownPausing(running: true));
    }

    [Fact]
    public void The_engine_pause_stops_everyone_and_each_goes_back_to_what_it_had()
    {
        var running = new TargetPause(false);
        var now = new TargetPause(false);
        var next = new TargetPause(false);
        now.PauseNow();
        next.PauseAtNextFile();
        foreach (var p in new[] { running, now, next }) p.EnginePaused();

        Is(running, false, true, false, false);
        Is(now, false, true, false, true);
        Is(next, false, true, true, true);

        Assert.True(running.EngineResumed());
        Assert.False(now.EngineResumed());
        Assert.False(next.EngineResumed());
        Is(running, true, false, false, false);
        Is(now, false, true, false, true);       // sigue pausado él, «ya»
        Is(next, false, false, true, true);     // vuelve a «entre ficheros»
    }

    [Fact]
    public void Resuming_a_target_during_the_engine_pause_waits_for_the_engine()
    {
        var p = new TargetPause(enginePaused: true);
        Is(p, false, true, false, false);
        p.PauseNow();
        Assert.False(p.Resume());   // aún en pausa general: no hay empujón
        Is(p, false, true, false, false);
        Assert.True(p.EngineResumed());
        Is(p, true, false, false, false);
    }

    [Fact]
    public async Task Pausing_and_resuming_from_many_threads_ends_consistent_and_wakes_every_waiter()
    {
        var p = new TargetPause(false);
        var waiters = new System.Collections.Concurrent.ConcurrentBag<Task>();
        await Parallel.ForAsync(0, 2000, Ct, (i, _) =>
        {
            switch (i % 5)
            {
                case 0: p.PauseNow(); break;
                case 1: p.PauseAtNextFile(); break;
                case 2: p.Resume(); break;
                case 3: p.EnginePaused(); break;
                default: p.EngineResumed(); break;
            }
            waiters.Add(p.WaitAsync(Ct));
            return ValueTask.CompletedTask;
        });
        p.Resume();
        p.EngineResumed();
        Is(p, true, false, false, false);
        await Task.WhenAll(waiters).WaitAsync(TimeSpan.FromSeconds(5), Ct);
    }
}
