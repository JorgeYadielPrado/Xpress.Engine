using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xpress.Engine.Copy.Next.Platforms;
using Xpress.Engine.Copy.Next.Platforms.Linux;
using Xpress.Engine.Copy.Next.Platforms.MacOS;
using Xpress.Engine.Copy.Next.Platforms.Windows;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Escribir sin la caché del sistema: que se apague de verdad, quién no lo admite y cambiarlo sobre la marcha.</summary>
public sealed class WriteModeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // El sistema contesta que sí aunque se le pida mal (el motor viejo en Apple Silicon): se mira la caché.
    [Fact]
    public async Task Without_cache_nothing_stays_in_the_system_cache()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "mincore, solo en macOS");
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 64L * 1024 * 1024);
        async Task<double> CachedAsync(WriteMode mode)
        {
            await using var engine = CopyEngine.Create();
            var target = await engine.AddTargetAsync(Directory.CreateDirectory(Path.Combine(dst.Path, mode.ToString())).FullName, new TargetConfig { WriteMode = mode });
            await engine.Copy([file], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            return Cached(Path.Combine(dst.Path, mode.ToString(), "a.bin"));
        }
        Assert.True(await CachedAsync(WriteMode.Unbuffered) < 0.1);
        Assert.True(await CachedAsync(WriteMode.Buffered) > 0.5);   // la medida distingue
    }

    /// <summary>Qué parte de un fichero está en la caché del sistema.</summary>
    private static double Cached(string path)
    {
        using var handle = File.OpenHandle(path);
        var length = (nuint)RandomAccess.GetLength(handle);
        var map = mmap(0, length, 1, 2, (int)handle.DangerousGetHandle(), 0);
        var pages = new byte[(int)length / Environment.SystemPageSize];
        Assert.Equal(0, mincore(map, length, pages));
        _ = munmap(map, length);
        return pages.Count(p => (p & 1) != 0) / (double)pages.Length;
    }

    [DllImport("libc")]
    private static extern nint mmap(nint at, nuint length, int protection, int flags, int fd, long offset);

    [DllImport("libc")]
    private static extern int munmap(nint at, nuint length);

    [DllImport("libc")]
    private static extern int mincore(nint at, nuint length, byte[] pages);

    [Fact]
    public void Each_system_says_when_a_device_does_not_take_it()
    {
        Assert.True(new WindowsPlatform().IsUnbufferedRejected(unchecked((int)0x80070057)));
        Assert.True(new LinuxPlatform().IsUnbufferedRejected(22));
        Assert.False(new LinuxPlatform().IsUnbufferedRejected(28));
        Assert.False(new MacPlatform().IsUnbufferedRejected(22));
    }

    private sealed class Refuses : IIoThrottle
    {
        public bool On { get; set; } = true;
        public Task BeforeReadAsync(string path, int size) => Task.CompletedTask;
        public Task BeforeWriteAsync(TargetId target, int size) => On ? throw new ReasonException(ReasonCode.UnbufferedNotSupported) : Task.CompletedTask;
    }

    // Unbuffered_not_supported_fails_without_retries_and_the_client_switches_to_buffered
    [Fact]
    public async Task A_device_that_does_not_take_it_fails_at_once_and_the_client_changes_it()
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("a.bin", 3_000_000);
        var disk = new Refuses();
        await using var engine = CopyEngine.Create(null, new EngineServices { Throttle = disk });
        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { WriteMode = WriteMode.Unbuffered });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(1, (await engine.Copy([file], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Failed);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), "sin reintentos");
        Assertions.NoPartials(dst.Path);

        disk.On = false;
        await target.SetWriteModeAsync(WriteMode.Buffered);
        Assert.Equal(1, (await engine.Copy([file], [target]).Completion.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Completed);
        Assertions.SameFile(file, Path.Combine(dst.Path, "a.bin"));
    }

    // Switching_to_unbuffered_with_an_unaligned_chunk_throws_like_adding_it
    [Fact]
    public async Task Changing_to_no_cache_with_an_unaligned_chunk_throws()
    {
        using var dst = new TempDir("dst");
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { Read = ReadMode.Isolated, Isolated = new IsolatedRead(1000, 10_000) });
        await Assert.ThrowsAsync<ArgumentException>(() => target.SetWriteModeAsync(WriteMode.Unbuffered));
    }

    // Los pequeños, con caché: sin ella pagan más de lo que ganan.
    [Fact]
    public void Small_files_keep_the_cache()
    {
        var config = new TargetConfig { WriteMode = WriteMode.Unbuffered };
        Assert.Equal(WriteMode.Buffered, config.ModeFor(config.WriteMode, config.SmallFileLimit));
        Assert.Equal(WriteMode.Unbuffered, config.ModeFor(config.WriteMode, config.SmallFileLimit + 1));
    }

    // Los trozos del motor van alineados: se escriben sin copiarlos; lo demás se copia y se rellena.
    [Fact]
    public void Only_what_is_not_aligned_is_copied()
    {
        var memory = AlignedBuffer.Allocate(3 * 4096);
        memory.Span.Fill(7);
        var buffer = new AlignedBuffer();
        Assert.True(buffer.Align(memory[..8192]).Equals(memory[..8192]));
        var last = buffer.Align(memory[..5000]);
        Assert.Equal(8192, last.Length);
        Assert.Equal((7, 0), (last.Span[4999], last.Span[5000]));
        Assert.Equal(4096, buffer.Align(memory.Slice(1, 4096)).Length);
        Assert.False(buffer.Align(memory.Slice(1, 4096)).Equals(memory.Slice(1, 4096)));
    }

    // Windows rechaza sin caché lo que no empiece alineado. Los trozos del motor lo están, y se escriben sin copiarlos.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void The_chunks_of_the_engine_are_aligned(int kind)
    {
        var buffer = Next.Features.Pipeline.BlockBuffer.Create((BlockMemory)kind == BlockMemory.Native ? Platform.Current : null, 7 * 1024 * 1024);
        ReadOnlyMemory<byte> chunk = buffer.Memory;
        Assert.True(new AlignedBuffer().Align(chunk).Equals(chunk));
        buffer.Free();
    }

    // Un parcial a medias se quita aunque naciera con su tamaño final.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_part_is_discarded_or_sealed_whole(int mode)
    {
        using var dir = new TempDir();
        var writer = new DiskWriter(Platform.Current, Platform.Current);
        var destination = Path.Combine(dir.Path, "a.bin");
        var part = writer.Start(destination, 6000, (WriteMode)mode);
        await part.WriteAsync(new byte[4096], 0, Ct);
        Assert.True(part.Discard());
        Assert.True(part.Discard());
        Assert.Empty(Directory.GetFiles(dir.Path));

        part = writer.Start(destination, 6000, (WriteMode)mode);
        await part.WriteAsync(new byte[6000], 0, Ct);
        part.Secure();
        part.Seal(DateTime.UtcNow);
        Assert.Equal(6000, new FileInfo(destination).Length);
    }
}
