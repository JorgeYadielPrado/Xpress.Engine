namespace Xpress.Engine.Copy.Tests.Scenarios;

/// <summary>La marca se escribe al conectar: un disco es un solo destino, y su alias va en ella y no es de nadie más.</summary>
public sealed class MarkOnArrivalScenarios : IDisposable
{
    private static readonly TimeSpan _timeout = TimeSpan.FromSeconds(30);
    private readonly TempDir _usb = new("usb");
    private readonly TempDir _other = new("other");
    private readonly TempDir _src = new("src");

    private static string MarkOf(TempDir dir) => Path.Combine(dir.Path, Paths.SessionMarker);

    private static async Task<string> MarkAsync(TempDir dir, string has)
    {
        for (var limit = DateTime.UtcNow + _timeout; ; await Task.Delay(20, TestContext.Current.CancellationToken))
        {
            if (Assertions.MarkText(dir.Path) is { } text && text.Contains(has, StringComparison.Ordinal))
            {
                return text;
            }

            Assert.True(DateTime.UtcNow < limit, $"sin «{has}» en la marca");
        }
    }

    [Fact]
    public async Task It_is_written_without_copying_anything_and_carries_the_alias()
    {
        await using (var engine = CopyEngine.Create())
        {
            var target = await engine.AddTargetAsync(_usb.Path);
            await MarkAsync(_usb, $"{await target.SessionAsync():D}");
            target.SetAlias("Ana");
            await MarkAsync(_usb, "ANA");
        }

        await using var elsewhere = CopyEngine.Create();
        Assert.Equal("ANA", await (await elsewhere.AddTargetAsync(_usb.Path)).AliasAsync());
    }

    [Fact]
    public async Task By_two_paths_it_is_one_target_and_can_go_on_by_the_other()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Los enlaces piden permisos.");
        var letter = _usb.Path + "-letra";
        Directory.CreateSymbolicLink(letter, _usb.Path);
        try
        {
            await using var engine = CopyEngine.Create();
            var target = await engine.AddTargetAsync(_usb.Path);
            await MarkAsync(_usb, $"{await target.SessionAsync():D}");

            Assert.Equal(target, await engine.AddTargetAsync(letter));
            await target.ReconnectAsync(letter);
            Assert.True(await target.IsConnectedAsync());
            Assert.Equal(letter, Assert.Single((await engine.SnapshotAsync()).Targets).Root);

            await engine.Copy([_src.File("a.bin", 5_000)], [target]).Completion.WaitAsync(_timeout, TestContext.Current.CancellationToken);
            Assert.Equal(["a.bin"], Assertions.Files(_usb.Path));
        }
        finally { Directory.Delete(letter); }
    }

    // Se va, o aún está volviendo: decir que no tiene marca lo haría pasar por otro.
    [Fact]
    public void One_that_does_not_answer_does_not_say_it_has_no_mark()
    {
        Assert.Equal(new MarkerSeen(true, null), Disks.At(_usb.Path).Marker.Look(_usb.Path));
        var gone = Path.Combine(_usb.Path, "fuera");
        Assert.Equal(new MarkerSeen(false, null), Disks.At(gone).Marker.Look(gone));
    }

    // Un disco clonado trae la marca del otro: ni es él ni se llama como él.
    [Fact]
    public async Task A_copied_mark_gives_neither_the_target_nor_the_alias()
    {
        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(_usb.Path);
        target.SetAlias("Ana");
        await File.WriteAllTextAsync(MarkOf(_other), await MarkAsync(_usb, "ANA"), TestContext.Current.CancellationToken);

        var clone = await engine.AddTargetAsync(_other.Path);
        Assert.NotEqual(target, clone);
        Assert.Null(await clone.AliasAsync());
        Assert.DoesNotContain("ANA", await MarkAsync(_other, $"{await clone.SessionAsync():D}"), StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => target.ReconnectAsync(_other.Path));
    }

    // La que trae la de otra copia la conserva hasta que se le copie algo: con ella se puede seguir.
    [Fact]
    public async Task One_that_brings_the_mark_of_another_copy_keeps_it_until_something_is_copied()
    {
        var theirs = Guid.NewGuid();
        await File.WriteAllTextAsync(MarkOf(_usb), $"XPRESS-COPY-SESSION\n{theirs:D}\n", TestContext.Current.CancellationToken);
        File.SetLastWriteTimeUtc(MarkOf(_usb), DateTime.UtcNow.AddYears(-1));

        await using var engine = CopyEngine.Create();
        var target = await engine.AddTargetAsync(_usb.Path);
        Assert.NotEqual(theirs, await target.SessionAsync());
        target.SetAlias("Ana");
        Assert.Contains($"{theirs:D}", await MarkAsync(_usb, "ANA"), StringComparison.Ordinal);

        await engine.Copy([_src.File("a.bin", 5_000)], [target]).Completion.WaitAsync(_timeout, TestContext.Current.CancellationToken);
        await MarkAsync(_usb, $"{await target.SessionAsync():D}\tANA");
    }

    public void Dispose()
    {
        _usb.Dispose();
        _other.Dispose();
        _src.Dispose();
    }
}
