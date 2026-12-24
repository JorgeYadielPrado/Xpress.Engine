using System.Diagnostics;
using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Tests.Core;

namespace Xpress.Engine.Copy.Tests.Performance;

/// <summary>
/// El coordinador único no puede ser el cuello de botella. Se compara su capacidad (transferencias por segundo con el
/// ciclo de mensajes que tendrá cada fichero) con lo que el motor copia de verdad con muchos ficheros pequeños, el caso que más
/// mensajes genera. Tiene que sobrar holgura de sobra.
/// </summary>
[Trait("Category", "Speed")]
public sealed class CoordinatorGateTests(ITestOutputHelper output)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Cuántas veces más rápido que la copia real debe ir el coordinador, como mínimo.</summary>
    private const double _requiredHeadroom = 10;

    private sealed record Start(long Id, int Target) : ICommand;
    private sealed record Finish(long Id) : ICommand;
    private sealed record Started(long Id, int Target) : IFact;
    private sealed record Ended(long Id, int Target, long Length) : IFact;
    private sealed record Snapshot : IRequest<(int Running, long Delivered)>;

    /// <summary>
    /// Features de juguete con el trabajo que harán las de verdad por fichero: tabla de transferencias,
    /// inventario por ruta, contadores de la tirada, lista de trabajo, ledger de mover, «No caben» y
    /// un observador que reparte el evento a la UI.
    /// </summary>
    private static (Rig Coordinator, EventHub<IFact> Hub) BuildLikeTheRealEngine(Action<Exception, object> fault)
    {
        var routes = new Routes();
        var running = new Dictionary<long, int>();
        var inventory = new Dictionary<(int, long), long>();
        var openByJob = new Dictionary<int, int> { [1] = 0 };
        var workList = new HashSet<long>();
        var moveLedger = new Dictionary<long, int>();
        var idleTargets = new HashSet<int>();
        long delivered = 0;
        var hub = new EventHub<IFact>();

        routes.Command<Start>((c, turn) =>
        {
            running[c.Id] = c.Target;
            turn.Publish(new Started(c.Id, c.Target));
        });
        routes.Command<Finish>((c, turn) =>
        {
            if (!running.Remove(c.Id, out var target))
            {
                return;
            }

            turn.Publish(new Ended(c.Id, target, 4096));
        });
        routes.Fact<Started>((f, _) => { workList.Add(f.Id); openByJob[1]++; idleTargets.Remove(f.Target); });
        routes.Fact<Ended>((f, _) => { inventory[(f.Target, f.Id)] = f.Length; delivered += f.Length; });
        routes.Fact<Ended>((_, _) => openByJob[1]--);
        routes.Fact<Ended>((f, _) => workList.Remove(f.Id));
        routes.Fact<Ended>((f, _) => moveLedger[f.Id] = moveLedger.GetValueOrDefault(f.Id) + 1);
        routes.Fact<Ended>((f, _) => { if (openByJob[1] == 0) { idleTargets.Add(f.Target); } });
        routes.Observe<Started>(hub.Publish);
        routes.Observe<Ended>(hub.Publish);
        routes.Request<Snapshot, (int, long)>((_, _) => (running.Count, delivered));
        return (new Rig(routes, TimeProvider.System, fault), hub);
    }

    [Fact]
    public async Task The_coordinator_has_far_more_capacity_than_a_real_copy_of_small_files()
    {
        var copyRate = await MeasureCopyAsync();
        var coordinatorRate = await MeasureCoordinatorAsync();
        var headroom = coordinatorRate / copyRate;

        output.WriteLine($"Copia real, pequeños a 3 destinos: {copyRate:N0} transferencias/s");
        output.WriteLine($"Coordinador, ciclo completo por transferencia: {coordinatorRate:N0} transferencias/s");
        output.WriteLine($"Holgura: {headroom:N1}x (mínimo {_requiredHeadroom}x)");
        Assert.True(headroom >= _requiredHeadroom, $"Holgura {headroom:N1}x < {_requiredHeadroom}x.");
    }

    /// <summary>Transferencias por segundo del coordinador: 50.000 ficheros a 3 destinos, desde 4 hilos.</summary>
    private static async Task<double> MeasureCoordinatorAsync()
    {
        const int files = 50_000;
        const int targets = 3;
        var faults = 0;
        var (coordinator, hub) = BuildLikeTheRealEngine((_, _) => Interlocked.Increment(ref faults));
        await using var _ = coordinator;
        using var ui = hub.Subscribe();
        var drain = Task.Run(async () => { await foreach (var __ in ui.Reader.ReadAllAsync(Ct)) { } }, Ct);

        var clock = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(worker => Task.Run(async () =>
        {
            for (long i = worker; i < (long)files * targets; i += 4)
            {
                coordinator.Post(new Start(i, (int)(i % targets)));
                coordinator.Post(new Finish(i));
                // La UI pide la foto de vez en cuando mientras se copia.
                if (i % 5_000 == 0)
                {
                    await coordinator.AskAsync(new Snapshot());
                }
            }
        }, Ct)));
        var (running, delivered) = await coordinator.AskAsync(new Snapshot());
        var elapsed = clock.Elapsed;
        hub.Complete();
        await drain;

        Assert.Equal(0, faults);
        Assert.Equal(0, running);
        Assert.Equal((long)files * targets * 4096, delivered);
        return files * targets / elapsed.TotalSeconds;
    }

    /// <summary>Transferencias por segundo del motor copiando de verdad ficheros pequeños a 3 destinos.</summary>
    private static async Task<double> MeasureCopyAsync()
    {
        const int files = 3_000;
        using var src = new TempDir("src");
        using var a = new TempDir("a");
        using var b = new TempDir("b");
        using var c = new TempDir("c");
        for (var i = 0; i < files; i++)
        {
            src.File($"Fotos/{i / 100:000}/IMG_{i:0000}.jpg", 4096, seed: i);
        }

        await using var engine = CopyEngine.Create();
        CopyTarget[] targets = [await engine.AddTargetAsync(a.Path), await engine.AddTargetAsync(b.Path), await engine.AddTargetAsync(c.Path)];
        var clock = Stopwatch.StartNew();
        var result = await engine.Copy([Path.Combine(src.Path, "Fotos")], targets).Completion.WaitAsync(TimeSpan.FromMinutes(5), Ct);
        var elapsed = clock.Elapsed;

        Assert.Equal(files * 3, result.Completed);
        return files * 3 / elapsed.TotalSeconds;
    }
}
