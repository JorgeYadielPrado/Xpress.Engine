using Xpress.Engine.Copy.Features.AlreadyThere;
using Xpress.Engine.Copy.Features.Planning;
using Scanned = Xpress.Engine.Copy.Features.Planning.SourceFile;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Lo repetido y los choques (<see cref="AlreadyThereRules"/>), sin disco: cada valor de cada opción.</summary>
public sealed class AlreadyThereRulesTests
{
    private static readonly TargetId _t = new(1);
    private static readonly JobId _before = new(1), _now = new(2);
    private static readonly DateTime _day = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);

    private static PlannedFile File(string source, string relative, long length = 10, string? drop = null, DateTime? date = null, ReasonCode? skip = null) =>
        new(_t, new Scanned(source, length, date ?? _day, "/", drop), relative, "/usb/" + relative, skip);

    private static KnownFile Known(string relative, KnownState state, long length = 10, JobId? job = null, string source = "/a/x", string? drop = null) =>
        new(relative, source, length, _day, job ?? _before, drop, state, new TransferId(7));

    private static void Put(TargetContents target, KnownFile file)
    {
        if (file.State == KnownState.Open)
        {
            target.Expect(file);
        }
        else if (file.State == KnownState.Delivered)
        {
            target.Deliver(file);
        }
        else
        {
            target.Outside(file);
        }
    }

    private static string Sift(RepeatedFiles repeats, PathConflicts conflicts, KnownFile[] known, bool isThere, params PlannedFile[] files)
    {
        var target = new TargetContents();
        foreach (var file in known)
        {
            Put(target, file);
        }

        var sifted = AlreadyThereRules.Sift(files, _now, new RepeatPolicy(repeats, conflicts, TimeSpan.FromSeconds(100)), _ => target, (_, _) => isThere, []);
        return string.Join(" ", sifted.Select(f => f.Skip is { } code ? $"{code}{(f.At is null ? "" : "@" + f.At)}" : f.Replace ? "replace" : "copy"));
    }

    [Theory]
    [InlineData(RepeatedFiles.SkipAcrossDrops, KnownState.Open, true, "AlreadyOnTarget@x")]
    [InlineData(RepeatedFiles.SkipAcrossDrops, KnownState.Delivered, true, "AlreadyOnTarget@x")]
    [InlineData(RepeatedFiles.SkipAcrossDrops, KnownState.Delivered, false, "copy")]    // lo borraron del disco
    [InlineData(RepeatedFiles.SkipAcrossDrops, KnownState.Outside, true, "copy")]       // falló o no cabía
    [InlineData(RepeatedFiles.CopyEveryPath, KnownState.Open, true, "copy")]
    [InlineData(RepeatedFiles.SkipAlways, KnownState.Open, true, "AlreadyOnTarget@x")]
    internal void The_same_file_in_another_path(RepeatedFiles repeats, KnownState state, bool isThere, string expected) =>
        Assert.Equal(expected, Sift(repeats, PathConflicts.Replace, [Known("x", state)], isThere, File("/otro/disco/x", "Show/x")));

    [Fact]
    public void Another_name_size_or_date_is_another_file()
    {
        KnownFile[] known = [Known("x", KnownState.Open)];
        Assert.Equal("copy copy copy", Sift(RepeatedFiles.SkipAlways, PathConflicts.Replace, known, true,
            File("/a/y", "Show/y"), File("/a/x", "S1/x", length: 11), File("/a/x", "S2/x", date: _day.AddMinutes(10))));
    }

    // Una carpeta con el mismo fichero en varias rutas llega entera; suelto y aparte, no se repite.
    [Theory]
    [InlineData(RepeatedFiles.SkipAcrossDrops, "copy copy AlreadyOnTarget@P/a/l")]
    [InlineData(RepeatedFiles.CopyEveryPath, "copy copy copy")]
    [InlineData(RepeatedFiles.SkipAlways, "copy AlreadyOnTarget@P/a/l AlreadyOnTarget@P/a/l")]
    internal void Inside_one_dropped_folder_and_apart(RepeatedFiles repeats, string expected) =>
        Assert.Equal(expected, Sift(repeats, PathConflicts.Replace, [], true,
            File("/s/P/a/l", "P/a/l", drop: "/s/P"), File("/s/P/b/l", "P/b/l", drop: "/s/P"), File("/s/l", "l")));

    [Theory]
    [InlineData(PathConflicts.Replace, KnownState.Open, true, "replace")]
    [InlineData(PathConflicts.Replace, KnownState.Delivered, true, "copy")]
    [InlineData(PathConflicts.KeepFirst, KnownState.Open, true, "PathTaken")]
    [InlineData(PathConflicts.KeepFirst, KnownState.Delivered, true, "PathTaken")]
    [InlineData(PathConflicts.KeepFirst, KnownState.Delivered, false, "copy")]
    internal void Another_file_in_the_same_path(PathConflicts conflicts, KnownState state, bool isThere, string expected) =>
        Assert.Equal(expected, Sift(RepeatedFiles.SkipAcrossDrops, conflicts, [Known("x", state)], isThere, File("/b/x", "x", length: 99)));

    // Dentro de una tirada, el primero en orden natural, digan lo que digan las opciones.
    [Fact]
    public void In_one_drop_the_first_keeps_the_path()
    {
        Assert.Equal("copy copy", Sift(RepeatedFiles.CopyEveryPath, PathConflicts.Replace, [], true, File("/a/x", "x"), File("/b/x", "x", length: 99)));   // el segundo lo omite quien encola
        Assert.Equal("PathTaken", Sift(RepeatedFiles.CopyEveryPath, PathConflicts.Replace, [Known("x", KnownState.Delivered, job: _now)], true, File("/b/x", "x", length: 99)));
    }

    // Una ruta que la sesión llenó y ya no tiene su fichero se repone, aunque haya otro igual en otra.
    [Fact]
    public void A_path_that_lost_its_file_gets_it_back() =>
        Assert.Equal("copy", Sift(RepeatedFiles.SkipAcrossDrops, PathConflicts.Replace,
            [Known("P/a/l", KnownState.Delivered), Known("P/b/l", KnownState.Delivered)], true, File("/s/P/b/l", "P/b/l", drop: "/s/P")));

    [Fact]
    public void If_the_one_on_its_way_does_not_arrive_what_was_there_counts_again()
    {
        var files = new TargetContents();
        Put(files, Known("x", KnownState.Delivered));
        files.Expect(Known("x", KnownState.Open, length: 99) with { Id = new TransferId(8) });
        Assert.Equal(99, files.At("x")!.Length);
        files.Drop("x", new TransferId(8));
        Assert.Equal((10, KnownState.Delivered), (files.At("x")!.Length, files.At("x")!.State));
    }

    // Muchos iguales en una carpeta (vacíos, licencias).
    [Theory]
    [InlineData(RepeatedFiles.SkipAcrossDrops, true)]
    [InlineData(RepeatedFiles.SkipAcrossDrops, false)]
    [InlineData(RepeatedFiles.SkipAlways, false)]
    internal void Many_equal_files_are_decided(RepeatedFiles repeats, bool isThere) => DecideEqualFiles(300, repeats, isThere);

    // Con miles, sin recorrer todos por cada uno.
    [Theory, Trait("Category", "Speed")]
    [InlineData(RepeatedFiles.SkipAcrossDrops, true)]
    [InlineData(RepeatedFiles.SkipAcrossDrops, false)]
    [InlineData(RepeatedFiles.SkipAlways, false)]
    internal void Thousands_of_equal_files_are_decided_at_once(RepeatedFiles repeats, bool isThere)
    {
        var took = DecideEqualFiles(30_000, repeats, isThere);
        Assert.True(took < TimeSpan.FromSeconds(1), $"Tardó {took.TotalMilliseconds:F0} ms");
    }

    /// <summary>Decide sobre tantos iguales, comprueba lo decidido y contesta lo que tardó en decidir.</summary>
    private static TimeSpan DecideEqualFiles(int count, RepeatedFiles repeats, bool isThere)
    {
        var target = new TargetContents();
        for (var i = 0; i < count; i++)
        {
            Put(target, Known($"Old/{i}/l", KnownState.Delivered, drop: "/s/Old", source: $"/s/Old/{i}/l"));
        }

        PlannedFile[] files = [.. Enumerable.Range(0, count).Select(i => File($"/s/P/{i}/l", $"P/{i}/l", drop: "/s/P"))];
        var policy = new RepeatPolicy(repeats, PathConflicts.Replace, TimeSpan.FromSeconds(2));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var checks = AlreadyThereRules.Checks(files, _now, policy, _ => target, _ => "/usb");
        var sifted = AlreadyThereRules.Sift(files, _now, policy, _ => target, (_, _) => isThere, []);
        for (var i = 0; i < count; i++)
        {
            target.Expect(target.At($"Old/{i}/l")!);
        }

        var took = watch.Elapsed;
        Assert.Equal(count, checks.Count);
        Assert.Equal(isThere ? 0 : repeats == RepeatedFiles.SkipAlways ? 1 : count, sifted.Count(f => f.Skip is null));
        return took;
    }
}
