using Xpress.Engine.Copy.Core;

namespace Xpress.Engine.Copy.Tests.Core;

/// <summary>El coordinador: un dueño por comando, reacciones en orden y en el mismo turno, efectos fuera.</summary>
public sealed class CoordinatorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan _limit = TimeSpan.FromSeconds(10);

    private sealed record Add(int Amount) : ICommand;
    private sealed record Added(int Total) : IFact;
    private sealed record Read : IRequest<int>;
    private sealed record Boom : ICommand;
    private sealed record Orphan : ICommand;
    private sealed record Save(int Total) : IEffect;
    private sealed record Ping(string Name) : ICommand;

    /// <summary>Una feature de juguete: un contador, su hecho y su efecto.</summary>
    private sealed class Counter
    {
        public int Total;
        public List<string> Log { get; } = [];

        public void Register(Routes routes)
        {
            routes.Command<Add>((c, turn) =>
            {
                Total += c.Amount;
                turn.Publish(new Added(Total));
                turn.Run(new Save(Total));
            });
            routes.Request<Read, int>((_, _) => Total);
            routes.Command<Boom>((_, turn) =>
            {
                Total += 1000;
                turn.Publish(new Added(Total));
                throw new InvalidOperationException("boom");
            });
        }
    }

    private static (Rig Coordinator, Counter Counter, List<Exception> Faults, List<int> Saved, Routes Routes) Build(
        Action<Routes>? more = null, TimeProvider? time = null)
    {
        var routes = new Routes();
        var counter = new Counter();
        counter.Register(routes);
        var saved = new List<int>();
        routes.Effect<Save>(s => { lock (saved) { saved.Add(s.Total); } });
        more?.Invoke(routes);
        var faults = new List<Exception>();
        var coordinator = new Rig(routes, time ?? TimeProvider.System, (e, _) => { lock (faults) { faults.Add(e); } });
        return (coordinator, counter, faults, saved, routes);
    }

    [Fact]
    public async Task A_request_sees_every_command_posted_before_it()
    {
        var (coordinator, _, faults, saved, _) = Build();
        await using var _ = coordinator;
        for (var i = 1; i <= 1000; i++)
        {
            Assert.True(coordinator.Post(new Add(1)));
        }

        Assert.Equal(1000, await coordinator.AskAsync(new Read()).WaitAsync(_limit, Ct));
        Assert.Empty(faults);
        // Los efectos se piden al cerrar cada lote: tras la respuesta, como mucho falta el último lote.
        await coordinator.DisposeAsync();
        Assert.Equal(1000, saved.Count);
        Assert.Equal(1000, saved[^1]);
    }

    [Fact]
    public async Task Reactions_run_in_the_same_turn_and_in_registration_order()
    {
        var order = new List<string>();
        var (coordinator, counter, _, _, _) = Build(routes =>
        {
            routes.Fact<Added>((f, _) => order.Add($"first:{f.Total}"));
            routes.Fact<Added>((f, _) => order.Add($"second:{f.Total}"));
            routes.Observe<Added>(f => order.Add($"observer:{f.Total}"));
        });
        await using var _ = coordinator;
        coordinator.Post(new Add(5));
        await coordinator.AskAsync(new Read()).WaitAsync(_limit, Ct);
        await coordinator.DisposeAsync();

        // Las reacciones cambian estado en el turno; el observador mira al cerrar el lote, después.
        Assert.Equal(["first:5", "second:5", "observer:5"], order);
        Assert.Equal(5, counter.Total);
    }

    [Fact]
    public async Task A_fact_published_by_a_reaction_is_propagated_in_the_same_turn()
    {
        var seen = new List<string>();
        var (coordinator, _, _, _, _) = Build(routes =>
        {
            routes.Fact<Added>((f, turn) => { if (f.Total < 3) { turn.Publish(new Added(f.Total + 1)); } });
            routes.Fact<Added>((f, _) => seen.Add(f.Total.ToString()));
        });
        await using var _ = coordinator;
        coordinator.Post(new Add(1));
        await coordinator.AskAsync(new Read()).WaitAsync(_limit, Ct);
        Assert.Equal(["1", "2", "3"], seen);
    }

    [Fact]
    public async Task A_failing_turn_is_abandoned_reported_and_the_coordinator_keeps_going()
    {
        var reacted = new List<int>();
        var (coordinator, counter, faults, saved, _) = Build(routes => routes.Fact<Added>((f, _) => reacted.Add(f.Total)));
        await using var _ = coordinator;
        coordinator.Post(new Boom());
        coordinator.Post(new Orphan());
        coordinator.Post(new Add(1));

        Assert.Equal(1001, await coordinator.AskAsync(new Read()).WaitAsync(_limit, Ct));
        await coordinator.DisposeAsync();
        // Boom lanzó tras publicar: su hecho no se propagó. Orphan no tiene dueño. Los dos se avisan.
        Assert.Equal([1001], reacted);
        Assert.Equal(2, faults.Count);
        Assert.Equal([1001], saved);
        Assert.Equal(1001, counter.Total);
    }

    [Fact]
    public async Task A_request_without_owner_fails_its_caller()
    {
        var (coordinator, _, _, _, _) = Build();
        await using var _ = coordinator;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.AskAsync(new Unowned()).WaitAsync(_limit, Ct));
        Assert.Equal(nameof(TextKey.CommandHasNoOwner), error.Data[Texts.KeyData]);
    }

    private sealed record Unowned : IRequest<int>;

    [Fact]
    public void A_command_has_exactly_one_owner_and_an_effect_one_runner()
    {
        var routes = new Routes();
        routes.Command<Add>((_, _) => { });
        Assert.Throws<InvalidOperationException>(() => routes.Command<Add>((_, _) => { }));
        routes.Effect<Save>(_ => { });
        Assert.Throws<InvalidOperationException>(() => routes.Effect<Save>(_ => { }));
    }

    [Fact]
    public async Task After_closing_nothing_more_is_accepted()
    {
        var (coordinator, _, _, _, _) = Build();
        await coordinator.DisposeAsync();
        Assert.False(coordinator.Post(new Add(1)));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => coordinator.AskAsync(new Read()));
    }

    // Un equipo sin pila arranca en otro año y luego se pone en hora: lo que esperaba no puede esperar un año.
    [Theory]
    [InlineData(-365)]
    [InlineData(365)]
    public async Task Changing_the_clock_does_not_change_a_wait(int days)
    {
        var time = new ManualTime();
        var fired = 0;
        var (coordinator, _, _, _, _) = Build(r =>
        {
            r.Command<Ping>((_, _) => Interlocked.Increment(ref fired));
            r.Request<Schedule, int>((_, turn) =>
            {
                turn.After(TimeSpan.FromSeconds(10), new Ping("a"));
                return 0;
            });
        }, time);
        await using var _ = coordinator;
        await coordinator.AskAsync(new Schedule()).WaitAsync(_limit, Ct);
        await Settle(coordinator);

        time.Changed = TimeSpan.FromDays(days);
        time.Advance(TimeSpan.FromSeconds(9));
        await Settle(coordinator);
        Assert.Equal(0, Volatile.Read(ref fired));
        time.Advance(TimeSpan.FromSeconds(1));
        await Settle(coordinator);
        Assert.Equal(1, Volatile.Read(ref fired));
    }

    [Fact]
    public async Task Timers_deliver_in_due_order_and_a_key_replaces_the_previous_wait()
    {
        var time = new ManualTime();
        var fired = new List<string>();
        var (coordinator, _, _, _, routes) = Build(r =>
        {
            r.Command<Ping>((p, _) => { lock (fired) { fired.Add(p.Name); } });
            r.Request<Schedule, int>((s, turn) =>
            {
                turn.After(TimeSpan.FromSeconds(30), new Ping("b"));
                turn.After(TimeSpan.FromSeconds(10), new Ping("a"));
                turn.After(TimeSpan.FromSeconds(20), new Ping("old"), key: "retry");
                turn.After(TimeSpan.FromSeconds(40), new Ping("retry"), key: "retry");
                turn.After(TimeSpan.FromSeconds(50), new Ping("cancelled"), key: "gone");
                turn.CancelTimer("gone");
                return 0;
            });
        }, time);
        await using var _ = coordinator;
        await coordinator.AskAsync(new Schedule()).WaitAsync(_limit, Ct);
        await Settle(coordinator);

        time.Advance(TimeSpan.FromSeconds(9));
        await Settle(coordinator);
        Assert.Empty(fired);

        // Contesta antes de poner el temporizador: si el reloj se le adelanta, lo vencido sale con el siguiente paso.
        for (var limit = DateTime.UtcNow + _limit; Count() < 3 && DateTime.UtcNow < limit;)
        {
            time.Advance(TimeSpan.FromSeconds(10));
            await Settle(coordinator);
        }

        time.Advance(TimeSpan.FromSeconds(60));
        await Settle(coordinator);
        Assert.Equal(["a", "b", "retry"], fired);

        int Count()
        {
            lock (fired)
            {
                return fired.Count;
            }
        }
    }

    private sealed record Schedule : IRequest<int>;

    /// <summary>Espera a que el coordinador atienda lo que ya tiene (incluido el aviso del temporizador).</summary>
    private static async Task Settle(Rig coordinator)
    {
        await coordinator.AskAsync(new Read()).WaitAsync(_limit, Ct);
        await coordinator.AskAsync(new Read()).WaitAsync(_limit, Ct);
    }
}
