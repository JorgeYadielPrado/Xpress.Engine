using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Dispatch;
using Xpress.Engine.Copy.Features.Pause;
using Xpress.Engine.Copy.Features.Pipeline;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Targets;
using Xpress.Engine.Copy.Features.Transfers;
using Xpress.Engine.Copy.Tests.Core;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>
/// Las reglas del reparto, sin disco: qué lecturas y copias se piden y cuándo. Aquí se prueba lo
/// que los escenarios no pueden ver desde fuera: que el origen se lee una vez para todos, que un volumen
/// nunca tiene dos lecturas a la vez y que un destino lento no frena a los demás.
/// </summary>
public sealed class DispatchTests
{
    private const long _mb = 1024 * 1024;
    private const int _chunk = 7 * 1024 * 1024;

    [Fact]
    public async Task A_disk_takes_reads_from_two_volumes_when_the_ram_allows()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 1);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]));
        await rig.ReadDoneAsync("V");   // a.mkv leído; el disco aún lo escribe

        await rig.QueueAsync(("W", "/w/b.mkv", 20 * _mb, [1]));

        // Hay RAM para los dos: el lector de W no espera a que el disco acabe lo de V.
        Assert.Equal(["/v/a.mkv", "/w/b.mkv"], rig.Reads.Select(r => r.Source));
    }

    [Fact]
    public async Task A_read_that_does_not_fit_in_the_ram_waits_before_starting()
    {
        // Techo de 4 trozos; cada lectura necesita 3 (su carril de 1 trozo, el que se escribe y el que se lee).
        await using var rig = await DispatchRig.StartAsync(targets: 2, targetRam: _chunk, sharedRam: 4L * _chunk);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("W", "/w/b.mkv", 20 * _mb, [2]));

        var first = Assert.Single(rig.Reads);   // la segunda no cabe: ni empieza
        Assert.Equal(3, first.Budget);

        await rig.ReadDoneAsync(first.Volume);
        Assert.Single(rig.Reads);               // lo leído sigue en el carril: la RAM aún no ha vuelto
        await rig.EndAsync(first.Lanes[0].Id);

        Assert.Equal(2, rig.Reads.Count);       // devuelta la RAM, empieza la otra
    }

    [Fact]
    public async Task A_read_alone_always_starts_even_with_a_tiny_ceiling()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 1, sharedRam: 1);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]));

        var read = Assert.Single(rig.Reads);
        Assert.Equal(1, read.Budget);
        Assert.Equal(1, read.Lanes[0].Capacity);
    }

    // Mientras le quepa en su RAM, un disco sigue recibiendo, aunque esté escribiendo. También con la RAM limitada.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_target_keeps_receiving_while_it_has_room_in_its_ram(bool limitRam)
    {
        await using var rig = await DispatchRig.StartAsync(targets: 1, targetRam: 60 * _mb, limitRam: limitRam);
        await rig.QueueAsync([.. Enumerable.Range(0, 5).Select(i => ("V", $"/v/{i}.mkv", 20 * _mb, new[] { 1 }))]);
        for (var i = 0; i < 3; i++)
        {
            await rig.ReadDoneAsync("V");
        }

        Assert.Equal(3, rig.Reads.Count);                            // 60 MB leídos y sin escribir: lleno

        await rig.WroteAsync(rig.IdOf(1, "/v/0.mkv"), 7 * 1024 * 1024);   // un trozo escrito ya deja sitio
        Assert.Equal("/v/3.mkv", rig.Reads[3].Source);
    }

    // La RAM de lo ya escrito vuelve al momento, sin esperar a que el fichero acabe: el techo de todos no se queda corto.
    [Fact]
    public async Task What_is_written_gives_its_ram_back_before_the_file_ends()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2, targetRam: _chunk, sharedRam: 4L * _chunk);
        await rig.QueueAsync(("V", "/v/a.mkv", 21 * _mb, [1]), ("W", "/w/b.mkv", 21 * _mb, [2]));
        await rig.ReadDoneAsync("V");
        Assert.Single(rig.Reads);
        await rig.WroteAsync(rig.IdOf(1, "/v/a.mkv"), 14 * 1024 * 1024);
        Assert.Equal("/w/b.mkv", rig.Reads[1].Source);
    }

    [Fact]
    public async Task Each_lane_carries_the_ram_of_its_target()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2, targetRam: 64 * _mb, maxRam: (2, 300 * _mb));
        await rig.QueueAsync(("V", "/v/a.mkv", 700 * _mb, [1, 2]));

        // En trozos de 7 MB: 64 MB son 10 y 300 MB, 43; la lectura reserva el carril mayor más dos.
        Assert.Equal([10, 43], rig.Reads[0].Lanes.Select(l => l.Capacity));
        Assert.Equal(45, rig.Reads[0].Budget);
    }

    [Fact]
    public async Task A_file_is_read_once_for_every_ready_target()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 3);
        await rig.QueueAsync(("V", "/src/a.mkv", 20 * _mb, [1, 2, 3]));

        var read = Assert.Single(rig.Reads);
        Assert.Equal("/src/a.mkv", read.Source);
        Assert.Equal([1, 2, 3], read.Lanes.Select(l => l.Target.Value));
        Assert.Empty(rig.Writes);
    }

    [Fact]
    public async Task A_volume_never_has_two_reads_at_once_but_two_volumes_do()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 3);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [2]), ("W", "/w/c.mkv", 20 * _mb, [3]));

        Assert.Equal(["/v/a.mkv", "/w/c.mkv"], rig.Reads.Select(r => r.Source).Order());

        await rig.ReadDoneAsync("V");

        Assert.Equal(["/v/a.mkv", "/v/b.mkv", "/w/c.mkv"], rig.Reads.Select(r => r.Source).Order());
    }

    [Fact]
    public async Task A_target_with_its_ram_full_does_not_join_the_next_read()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2, targetRam: 20 * _mb);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1, 2]));
        await rig.ReadDoneAsync("V");
        await rig.EndAsync(rig.Reads[0].Lanes.Single(l => l.Target.Value == 2).Id);   // el 2 ya lo escribió; el 1 no

        await rig.QueueAsync(("V", "/v/b.mkv", 20 * _mb, [1, 2]));

        var second = rig.Reads[1];
        Assert.Equal([2], second.Lanes.Select(l => l.Target.Value));   // el 1 no frena al 2: lo leerá luego

        await rig.EndAsync(rig.Reads[0].Lanes.Single(l => l.Target.Value == 1).Id);
        await rig.ReadDoneAsync("V");

        var third = rig.Reads[2];
        Assert.Equal("/v/b.mkv", third.Source);
        Assert.Equal([1], third.Lanes.Select(l => l.Target.Value));
    }

    [Fact]
    public async Task Small_files_are_copied_by_each_target_one_at_a_time_in_order()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.QueueAsync(("V", "/v/1.txt", 10, [1, 2]), ("V", "/v/2.txt", 10, [1, 2]), ("V", "/v/3.txt", 10, [1, 2]));

        Assert.Empty(rig.Reads);
        Assert.Equal([(1, "/v/1.txt"), (2, "/v/1.txt")], rig.Writes.Select(w => (w.Target.Value, w.Source)));

        await rig.EndAsync(rig.Writes[0].Id);

        Assert.Equal((1, "/v/2.txt"), (rig.Writes[2].Target.Value, rig.Writes[2].Source));
        Assert.Equal(3, rig.Writes.Count);
    }

    [Fact]
    public async Task An_isolated_target_copies_by_itself_and_never_joins_a_shared_read()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2, isolated: [2]);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1, 2]), ("V", "/v/b.mkv", 20 * _mb, [2]));

        var read = Assert.Single(rig.Reads);
        Assert.Equal([1], read.Lanes.Select(l => l.Target.Value));
        var write = Assert.Single(rig.Writes);
        Assert.Equal((2, "/v/a.mkv"), (write.Target.Value, write.Source));
    }

    // El 1 copia un pequeño: el grande se lee una vez para los dos, y él lo escribe al acabar.
    [Fact]
    public async Task A_target_copying_a_small_file_still_joins_the_read()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.QueueAsync(("V", "/v/1.txt", 10, [1]), ("V", "/v/a.mkv", 20 * _mb, [1, 2]));

        Assert.Equal("/v/1.txt", Assert.Single(rig.Writes).Source);
        Assert.Equal([1, 2], Assert.Single(rig.Reads).Lanes.Select(l => l.Target.Value));
    }

    [Fact]
    public async Task What_ends_before_starting_leaves_its_queue_and_never_frees_a_busy_target()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2, isolated: [1]);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [1]), ("V", "/v/c.mkv", 20 * _mb, [1, 2]));
        var copying = Assert.Single(rig.Writes);                        // el aislado copia a.mkv
        var waitingB = rig.IdOf(1, "/v/b.mkv");
        var waitingC = rig.IdOf(2, "/v/c.mkv");
        var readC = Assert.Single(rig.Reads);                           // c.mkv para el 2, ya leyéndose
        Assert.Equal(waitingC, Assert.Single(readC.Lanes).Id);

        await rig.EndAsync(waitingB);                                   // b.mkv se cancela antes de empezar

        Assert.Single(rig.Writes);                                      // el 1 sigue ocupado con a.mkv: nada nuevo

        await rig.EndAsync(copying.Id);

        Assert.Equal("/v/c.mkv", rig.Writes[1].Source);                // b.mkv salió de la cola: va c.mkv
    }

    // Cien ficheros de un disco lleno o parado delante no tapan lo de los demás, grandes o pequeños.
    [Theory]
    [InlineData(20 * _mb)]
    [InlineData(10)]
    public async Task A_long_queue_of_a_stopped_target_never_hides_the_work_of_another(long length)
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.StopAsync(1);
        await rig.QueueAsync([.. Enumerable.Range(0, 200).Select(i => ("V", $"/v/a{i}", length, new[] { 1 })), ("V", "/v/b", length, [2])]);

        Assert.Equal(["/v/b"], rig.Reads.Select(r => r.Source).Concat(rig.Writes.Select(w => w.Source)));
    }

    // Un disco en pausa no deja atrás el fichero que comparte: el otro lo recibe en su orden.
    [Fact]
    public async Task A_stopped_target_does_not_push_back_the_files_it_shares()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.StopAsync(2);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1, 2]), ("V", "/v/b.mkv", 20 * _mb, [1]));
        Assert.Equal("/v/a.mkv", Assert.Single(rig.Reads).Source);
    }

    // Con la RAM de proceso llena nadie empieza una lectura para él; con la extra solo se suma a la de otro.
    [Fact]
    public async Task The_extra_ram_joins_a_read_but_never_starts_one()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2, targetRam: 20 * _mb, extraRam: 20 * _mb);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]));
        await rig.ReadDoneAsync("V");                                   // el 1 tiene 20 MB: su RAM, llena
        await rig.QueueAsync(("V", "/v/b.mkv", 20 * _mb, [1]));
        Assert.Single(rig.Reads);

        await rig.QueueAsync(("V", "/v/c.mkv", 20 * _mb, [1, 2]));       // el 2 está libre: se lee, y el 1 se suma
        Assert.Equal("/v/c.mkv", rig.Reads[1].Source);
        Assert.Equal([1, 2], rig.Reads[1].Lanes.Select(l => l.Target.Value));
    }

    // Copiar un pequeño no le quita la ayuda.
    [Fact]
    public async Task A_helper_reads_for_a_target_copying_a_small_file()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.HelpAsync("V", "G", "/v/b.mkv");
        await rig.QueueAsync(("V", "/v/1.txt", 10, [2]), ("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [2]));
        Assert.Equal(["/v/a.mkv", "/G/v/b.mkv"], rig.Reads.Select(r => r.Source));
    }

    // Uno que vuelve a la cola no gana puesto.
    [Fact]
    public void Going_back_to_the_queue_does_not_make_a_file_count_for_more_targets()
    {
        var entry = new SourceEntry("/v/a", 10, new TransferId(1));
        entry.Join(new TransferId(1), new TargetId(1));
        entry.Join(new TransferId(2), new TargetId(2));
        entry.Members.RemoveAt(0);
        entry.Join(new TransferId(1), new TargetId(1));
        Assert.Equal(2, entry.Fanout);
    }

    // El que ayuda lee para quien no tiene nada que escribir, solo lo que tiene, y deja la fecha del original.
    [Fact]
    public async Task A_helper_reads_what_it_has_for_a_target_with_nothing_to_write()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 3);
        await rig.HelpAsync("V", "G", "/v/b.mkv", "/v/c.mkv");
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [2]), ("V", "/v/d.mkv", 20 * _mb, [3]));
        Assert.Equal([("V", "/v/a.mkv"), ("G", "/G/v/b.mkv")], rig.Reads.Select(r => (r.Volume, r.Source)));   // d no lo tiene
        Assert.Equal([false, true], rig.Reads.Select(r => r.Original is not null));

        await rig.QueueAsync(("V", "/v/c.mkv", 20 * _mb, [1]));
        await rig.ReadDoneAsync("V");       // V sigue con d.mkv para el 3; el 1 aún escribe a.mkv
        await rig.ReadDoneAsync("G");
        Assert.Equal("/v/d.mkv", rig.Reads[^1].Source);
        Assert.Equal(3, rig.Reads.Count);   // G está libre y tiene c.mkv, pero el 1 ya tiene qué escribir
    }

    // De un disco en pausa no se lee nada, tampoco para ayudar a otro.
    [Fact]
    public async Task A_paused_disk_does_not_help_either()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.HelpAsync("V", "G", "/v/b.mkv");
        await rig.PauseReaderAsync("G", true);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [2]));
        Assert.Equal("/v/a.mkv", Assert.Single(rig.Reads).Source);
        await rig.PauseReaderAsync("G", false);
        Assert.Equal("/G/v/b.mkv", rig.Reads[^1].Source);
    }

    // Lo que no pudo leer lo lee el original.
    [Fact]
    public async Task What_a_helper_failed_to_read_is_never_asked_to_it_again()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 2);
        await rig.HelpAsync("V", "G", "/v/b.mkv");
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [2]));
        await rig.RequeueAsync(rig.IdOf(2, "/v/b.mkv"));
        await rig.ReadDoneAsync("G", failed: true);
        Assert.Equal(2, rig.Reads.Count);
        await rig.ReadDoneAsync("V");
        Assert.Equal(("V", "/v/b.mkv"), (rig.Reads[2].Volume, rig.Reads[2].Source));
    }

    // Un disco que ayuda y además tiene lo suyo: primero lo suyo, y nunca dos a la vez.
    [Fact]
    public async Task A_helper_with_its_own_work_does_that_first()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 3);
        await rig.HelpAsync("V", "W", "/v/b.mkv");
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1]), ("V", "/v/b.mkv", 20 * _mb, [2]), ("W", "/w/c.mkv", 20 * _mb, [3]));
        Assert.Equal(["/v/a.mkv", "/w/c.mkv"], rig.Reads.Select(r => r.Source));
        await rig.ReadDoneAsync("W");
        Assert.Equal(("W", "/W/v/b.mkv"), (rig.Reads[2].Volume, rig.Reads[2].Source));
    }

    // Cada disco acaba de prepararse cuando le toca. El lector los espera: si no, leería el fichero una vez por cada uno.
    [Fact]
    public async Task A_file_waits_for_the_targets_that_are_about_to_be_ready()
    {
        await using var rig = await DispatchRig.StartAsync(targets: 3);
        rig.Prepare(1, 2, 3);
        await rig.QueueAsync(("V", "/v/a.mkv", 20 * _mb, [1, 2, 3]));
        await rig.ReadyAsync(1);
        await rig.ReadyAsync(3);
        Assert.Empty(rig.Reads);
        await rig.ReadyAsync(2);
        Assert.Equal([1, 2, 3], Assert.Single(rig.Reads).Lanes.Select(l => l.Target.Value));
    }

    // Un lector vive mientras tiene qué leer: con el último fichero desaparece, y con otro nace de nuevo.
    [Fact]
    public void A_reader_exists_only_while_it_has_something_to_read()
    {
        var state = new DispatchState(new TargetRegistry(), MemoryProfileOf());
        Waiting File(long id) => new(new TransferInfo(new TransferId(id), new JobId(1), new TargetId(1), $"/v/{id}", $"/t/{id}", 10), Route.Shared, "V");
        var (a, b) = (File(1), File(2));
        state.Enqueue(a);
        state.Enqueue(b);
        state.Dequeue(a);
        Assert.Single(state.Volumes);
        state.Dequeue(b);
        Assert.Empty(state.Volumes);
        state.Enqueue(a);
        Assert.Single(state.Volumes);
    }

    private static MemoryProfile MemoryProfileOf() => new(MemoryPreset.Advanced, MemoryMode.Bounded, 8L * 1024 * _mb, 256 * _mb, 0, 0, false);

    /// <summary>El reparto solo, con los hechos que lo mueven y los efectos que pide.</summary>
    private sealed class DispatchRig : IAsyncDisposable
    {
        private readonly Rig _rig;
        private readonly Dictionary<TransferId, TransferInfo> _infos = [];
        private readonly List<ReadShared> _reads = [];
        private readonly List<WriteFile> _writes = [];
        private long _lastId;
        private TaskCompletionSource? _barrier;

        private sealed class Places : ITargetPlaces
        {
            public string? RootOf(TargetId id) => $"/t{id.Value}";
            public HashSet<TargetId> Stopped { get; } = [];
            public bool IsConnected(TargetId id) => true;
            public HashSet<TargetId> AboutToStart { get; } = [];
            public bool CanStart(TargetId id) => !Stopped.Contains(id) && !AboutToStart.Contains(id);
            public WriteMode WriteModeOf(TargetId id) => WriteMode.Buffered;
            public bool IsAboutToStart(TargetId id) => AboutToStart.Contains(id);
            public HashSet<TargetId> Held { get; } = [];
            public bool IsHeld(TargetId id) => Held.Contains(id);
            public bool IsTouched(TargetId id) => false;
            public bool IsBrieflyStopped(TargetId id) => false;
        }

        private readonly Places _places = new();

        private DispatchRig(MemoryProfile memory)
        {
            var routes = new Routes();
            new DispatchFeature(_places, Disks.Everywhere(), memory, _chunk).Register(routes);
            routes.Command<Emit>((e, turn) => { foreach (var fact in e.Facts) { turn.Publish(fact); } turn.Publish(new Barrier()); });
            routes.Observe<Barrier>(_ => _barrier?.TrySetResult());
            routes.Effect<ReadShared>(r => { lock (_reads) { _reads.Add(r); } });
            routes.Effect<WriteFile>(w => { lock (_writes) { _writes.Add(w); } });
            routes.Effect<CopyIsolated>(c => { lock (_writes) { _writes.Add(new WriteFile(c.Id, c.Target, c.Root, c.Source, c.Destination, c.Length)); } });
            _rig = new Rig(routes, TimeProvider.System, (e, _) => throw e);
        }

        public IReadOnlyList<ReadShared> Reads
        {
            get
            {
                lock (_reads)
                {
                    return [.. _reads];
                }
            }
        }

        public IReadOnlyList<WriteFile> Writes
        {
            get
            {
                lock (_writes)
                {
                    return [.. _writes];
                }
            }
        }

        public static async Task<DispatchRig> StartAsync(
            int targets, long targetRam = 256 * _mb, int[]? isolated = null, bool limitRam = false, (int Target, long Ram)? maxRam = null, long sharedRam = 8L * 1024 * _mb, long extraRam = 0)
        {
            var rig = new DispatchRig(new MemoryProfile(MemoryPreset.Advanced, MemoryMode.Bounded, sharedRam, targetRam, extraRam, 0, limitRam));
            var facts = Enumerable.Range(1, targets).Select(i => (IFact)new TargetRegistered(new TargetId(i), $"/t{i}",
                new TargetConfig
                {
                    Read = isolated?.Contains(i) == true ? ReadMode.Isolated : ReadMode.Shared,
                    MaxRam = maxRam?.Target == i ? maxRam.Value.Ram : null,
                }));
            await rig.SendAsync([.. facts]);
            return rig;
        }

        public Task QueueAsync(params (string Volume, string Source, long Length, int[] Targets)[] files)
        {
            var queued = new List<QueuedTransfer>();
            foreach (var target in files.SelectMany(f => f.Targets).Distinct().Order())
            {
                foreach (var file in files.Where(f => f.Targets.Contains(target)))
                {
                    var info = new TransferInfo(new TransferId(++_lastId), new JobId(1), new TargetId(target), file.Source, $"/t{target}{file.Source}", file.Length);
                    _infos[info.Id] = info;
                    queued.Add(new QueuedTransfer(info, file.Source, file.Volume));
                }
            }
            return SendAsync(new TransfersQueued(queued));
        }

        /// <summary>El disco ayuda con esos ficheros: los tiene bajo su nombre.</summary>
        public Task HelpAsync(string volume, string disk, params string[] files) => SendAsync(new ReaderChanged(volume, false, 1, [disk]),
            new HelperHas(volume, disk, files.ToDictionary(f => f, f => new Copy.Features.Planning.SourceFile($"/{disk}{f}", 20 * _mb, default, disk))));

        public Task PauseReaderAsync(string volume, bool paused) => SendAsync(new ReaderChanged(volume, paused, 1, []));

        public Task RequeueAsync(TransferId id) => SendAsync(new TransferRequeued(_infos[id]));

        /// <summary>A esos solo les falta su marca.</summary>
        public void Prepare(params int[] targets) => _places.AboutToStart.UnionWith(targets.Select(t => new TargetId(t)));

        public Task ReadyAsync(int target)
        {
            _places.AboutToStart.Remove(new TargetId(target));
            return SendAsync(new TargetGatesChanged([new TargetGate(new TargetId(target), CanStart: true, Halted: false)]));
        }

        public Task StopAsync(int target)
        {
            _places.Stopped.Add(new TargetId(target));
            return SendAsync(new TargetGatesChanged([new TargetGate(new TargetId(target), CanStart: false, Halted: true)]));
        }

        public TransferId IdOf(int target, string source) =>
            _infos.Values.Single(i => i.TargetId.Value == target && i.SourcePath == source).Id;

        public Task ReadDoneAsync(string volume, bool failed = false) => SendAsync(new ReadDoneFact(Reads.Last(r => r.Volume == volume).Id, failed));

        public Task WroteAsync(TransferId id, int bytes)
        {
            _rig.Post(new LaneWrote(id, bytes));
            return SendAsync([]);
        }

        public Task EndAsync(TransferId id) => SendAsync(new TransferEnded(_infos[id], "", Ending.Completed, null, null, WasQueued: true));

        private async Task SendAsync(params IFact[] facts)
        {
            _barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // SharedReadDone es un comando del reparto: se manda tal cual; lo demás son hechos.
            if (facts is [ReadDoneFact done])
            {
                _rig.Post(new SharedReadDone(done.Read, done.Failed));
                _rig.Post(new Emit([]));
            }
            else
            {
                _rig.Post(new Emit(facts));
            }

            await _barrier.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        public ValueTask DisposeAsync() => _rig.DisposeAsync();

        private sealed record Emit(IReadOnlyList<IFact> Facts) : ICommand;
        private sealed record Barrier : IFact;
        private sealed record ReadDoneFact(long Read, bool Failed) : IFact;
    }
}
