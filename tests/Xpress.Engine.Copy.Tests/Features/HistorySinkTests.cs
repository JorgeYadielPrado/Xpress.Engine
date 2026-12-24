using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Platforms;
using Sink = Xpress.Engine.Copy.Features.History.FileHistorySink;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>El historial en ficheros: cortes, disco que falla, cambio de día y cuántas veces se asegura.</summary>
public sealed class HistorySinkTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Disk : IDiskFiles
    {
        private int _flushes;
        public int Flushes => Volatile.Read(ref _flushes);
        public long FlushEvery => long.MaxValue;
        public SafeFileHandle Create(string path, long length, WriteMode mode) => throw new NotSupportedException();
        public void Flush(SafeFileHandle handle) => Interlocked.Increment(ref _flushes);
        public void Secure(string path) => throw new NotSupportedException();
        public bool DeleteFile(string path) => throw new NotSupportedException();
        public bool DeleteEmptyFolder(string path) => throw new NotSupportedException();
        public void Hide(string path) => throw new NotSupportedException();
    }

    private static readonly DateTimeOffset _noon = new(DateTime.Today.AddHours(12));

    private static HistoryEntry Entry(string name, DateTimeOffset? at = null) =>
        new(at ?? _noon, HistoryEvent.Copied, Guid.Empty, "/x", new Dictionary<string, string>(), new Dictionary<string, string>(), name, "/s/" + name, 1);

    private static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(at.LocalDateTime);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < limit, "No llegó");
            await Task.Delay(10, Ct);
        }
    }

    [Fact]
    public async Task A_burst_arrives_whole_and_in_order_and_is_secured_a_few_times()
    {
        using var dir = new TempDir();
        var disk = new Disk();
        await using var sink = new Sink(dir.Path, disk, TimeProvider.System);
        for (var i = 0; i < 3_000; i++)
        {
            sink.Write(Entry($"f{i}"));
        }

        await WaitUntilAsync(() => DayHistory.Read(dir.Path, Day(_noon)).Count == 3_000);
        Assert.Equal(Enumerable.Range(0, 3_000).Select(i => $"f{i}"), DayHistory.Read(dir.Path, Day(_noon)).Select(e => e.Path));
        await WaitUntilAsync(() => disk.Flushes > 0);                        // sin que llegue nada más, se asegura
    }

    // Llegan sueltas, como en una copia de verdad: una vez por segundo, no por línea.
    [Fact]
    public async Task Lines_that_drip_in_are_not_secured_one_by_one()
    {
        using var dir = new TempDir();
        var disk = new Disk();
        await using (var sink = new Sink(dir.Path, disk, TimeProvider.System))
        {
            for (var i = 0; i < 60; i++)
            {
                sink.Write(Entry($"f{i}"));
                await Task.Delay(10, Ct);
            }
        }

        Assert.InRange(disk.Flushes, 1, 10);
        Assert.Equal(60, DayHistory.Read(dir.Path, Day(_noon)).Count);
    }

    [Fact]
    public async Task A_line_cut_in_half_is_skipped_and_the_next_one_starts_clean()
    {
        using var dir = new TempDir();
        var path = DayHistory.PathOf(dir.Path, Day(_noon));
        await using (var sink = new Sink(dir.Path, new Disk(), TimeProvider.System))
        {
            sink.Write(Entry("a"));
        }

        await File.AppendAllTextAsync(path, "{\"at\":\"2026-", Ct);
        await using (var sink = new Sink(dir.Path, new Disk(), TimeProvider.System))
        {
            sink.Write(Entry("b"));
        }

        Assert.Equal(["a", "b"], DayHistory.Read(dir.Path, Day(_noon)).Select(e => e.Path));
        Assert.Empty(DayHistory.Read(Path.Combine(dir.Path, "nada"), Day(_noon)));
    }

    [Fact]
    public async Task Each_day_has_its_file()
    {
        using var dir = new TempDir();
        await using (var sink = new Sink(dir.Path, new Disk(), TimeProvider.System))
        {
            sink.Write(Entry("hoy"));
            sink.Write(Entry("mañana", _noon.AddDays(1)));
        }
        Assert.Equal("hoy", Assert.Single(DayHistory.Read(dir.Path, Day(_noon))).Path);
        Assert.Equal("mañana", Assert.Single(DayHistory.Read(dir.Path, Day(_noon.AddDays(1)))).Path);
    }

    // Su disco no está: las líneas esperan y entran cuando vuelve, sin perderse ni cambiar de orden.
    [Fact]
    public async Task Lines_wait_while_its_disk_fails()
    {
        using var dir = new TempDir();
        var folder = Path.Combine(dir.Path, "historial");
        await File.WriteAllTextAsync(folder, "no es una carpeta", Ct);
        await using var sink = new Sink(folder, new Disk(), TimeProvider.System);
        sink.Write(Entry("a"));
        sink.Write(Entry("b"));
        await Task.Delay(2_500, Ct);                                         // ya lo intentó más de una vez
        File.Delete(folder);
        await WaitUntilAsync(() => DayHistory.Read(folder, Day(_noon)).Count == 2);   // sin que llegue ninguna más
        Assert.Equal(["a", "b"], DayHistory.Read(folder, Day(_noon)).Select(e => e.Path));
    }
}
