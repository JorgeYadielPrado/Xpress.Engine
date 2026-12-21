using Xpress.Engine.Copy.Next.Features.Pipeline;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>
/// Un parcial solo se sella si se escribió entero y en orden: un hueco dejaría el tamaño bien y ceros
/// dentro (un ejecutable roto con su nombre final).
/// </summary>
public sealed class SequentialWriteTests
{
    [Fact]
    public void Chunks_in_order_that_add_up_to_the_file_pass()
    {
        var order = new SequentialWrite(250);
        order.Next(0, 100);
        order.Next(100, 100);
        order.Next(200, 50);

        order.Complete();
        Assert.Equal(250, order.Written);
    }

    [Theory]
    [InlineData(150)]   // un hueco: falta el trozo de 100 a 150
    [InlineData(50)]    // un solape: se escribiría dos veces lo mismo
    [InlineData(0)]     // un trozo repetido
    public void A_chunk_out_of_place_fails_the_attempt(long offset)
    {
        var order = new SequentialWrite(300);
        order.Next(0, 100);

        var error = Assert.Throws<ReasonException>(() => order.Next(offset, 100));
        Assert.Equal(ReasonCode.IncompleteWrite, error.Code);
    }

    [Fact]
    public void An_empty_chunk_fails_the_attempt()
    {
        var order = new SequentialWrite(100);
        Assert.Equal(ReasonCode.IncompleteWrite, Assert.Throws<ReasonException>(() => order.Next(0, 0)).Code);
    }

    [Theory]
    [InlineData(200)]   // faltó el final
    [InlineData(400)]   // sobró
    public void Ending_with_more_or_less_than_the_file_fails_the_attempt(long expected)
    {
        var order = new SequentialWrite(expected);
        order.Next(0, 300);

        Assert.Equal(ReasonCode.IncompleteWrite, Assert.Throws<ReasonException>(order.Complete).Code);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public async Task A_source_cut_short_mid_copy_never_lands_half_written(bool isolated, int retries)
    {
        using var src = new TempDir("src");
        using var dst = new TempDir("dst");
        var file = src.File("app.exe", 12 * 1024 * 1024, seed: 1);
        var reads = 0;
        var throttle = new CutAfterFirstRead(file, () => Interlocked.Increment(ref reads));

        await using var engine = CopyEngine.Create(new EngineOptions { SharedChunk = 1024 * 1024 }, new EngineServices { Throttle = throttle });
        var target = await engine.AddTargetAsync(dst.Path, new TargetConfig { Read = isolated ? ReadMode.Isolated : ReadMode.Shared });
        var options = new CopyOptions { Retries = retries, RetryDelays = [TimeSpan.Zero] };
        var result = await engine.Copy([file], [target], options).Completion.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);

        if (retries == 0)
        {
            // Sin reintentos, falla: lo escrito no era el fichero entero.
            Assert.Equal(1, result.Failed);
            Assert.False(File.Exists(Path.Combine(dst.Path, "app.exe")));
        }
        else
        {
            // Con reintentos, el siguiente mira el origen otra vez y copia la versión nueva, entera.
            Assert.Equal(1, result.Completed);
            Assertions.SameFile(file, Path.Combine(dst.Path, "app.exe"));
        }
        Assertions.NoPartials(dst.Path);
    }

    /// <summary>Tras la primera lectura, el origen se queda a la mitad (alguien lo trunca mientras se copia).</summary>
    private sealed class CutAfterFirstRead(string path, Func<int> count) : IIoThrottle
    {
        public Task BeforeReadAsync(string source, int size)
        {
            if (count() == 2)
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.SetLength(stream.Length / 2);
            }
            return Task.CompletedTask;
        }

        public Task BeforeWriteAsync(TargetId target, int size) => Task.CompletedTask;
    }
}
