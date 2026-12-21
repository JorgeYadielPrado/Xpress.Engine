using System.Text;
using Xpress.Engine.Copy.Next.Features.Planning;
using Xpress.Engine.Copy.Next.Features.Sync;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Qué sobra y qué se mueve (<see cref="SyncRules"/>), sin disco. Lo que importa: qué no se borra.</summary>
public sealed class SyncRulesTests
{
    private static readonly DateTime Day = new(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TargetId T = new(1);

    private static string P(string path) => path.Replace('/', Path.DirectorySeparatorChar);

    private static string Deleted(string[] expected, string[] present, string[]? open = null, string[]? thrown = null) =>
        string.Join(" ", SyncRules.Compute(new SyncRequest(T, P("/usb"), CopyMode.Mirror, TimeSpan.FromSeconds(100), ["Show"],
            [.. expected.Select(e => new ExpectedFile(P(e), 1, Day, true))], (open ?? []).Select(P).ToHashSet(Paths.Comparer), [.. (thrown ?? []).Select(P)]),
            [.. present.Select(x => new PresentFile(P(x), 1, Day))]).Delete.Select(d => d.Path.Replace(Path.DirectorySeparatorChar, '/')));

    [Fact]
    public void What_is_not_expected_nor_on_its_way_is_deleted() =>
        Assert.Equal("Show/x", Deleted(["Show/a"], ["Show/a", "Show/x", "Show/y"], open: ["Show/y"]));

    // Un USB puede listar «é» como «e» + «´», o el nombre con otras mayúsculas: es el mismo fichero.
    [Fact]
    public void The_same_name_written_another_way_is_never_extra() =>
        Assert.Equal("", Deleted(["Show/Canción ñ.mp3".Normalize(NormalizationForm.FormC), "Show/Foto.JPG", "Show/\uFEFFnota.txt"],
            ["Show/Canción ñ.mp3".Normalize(NormalizationForm.FormD), "Show/foto.jpg", "Show/nota.txt"]));

    [Fact]
    public void Nothing_inside_a_dropped_folder_is_deleted() =>
        Assert.Equal("Show/x", Deleted(["Show/a"], ["Show/x", "Show/origen/y"], thrown: ["/usb/Show/origen"]));

    [Fact]
    public void A_target_is_refused_when_deleting_would_not_be_safe()
    {
        SyncOrder Order(bool incomplete, IReadOnlyList<string>? scopes) =>
            new(CopyMode.Mirror, default, incomplete, new Dictionary<TargetId, IReadOnlyList<string>?> { [T] = scopes }, []);
        SyncView View(bool online) => new(T, "/usb", online, new HashSet<string>());
        Assert.Null(SyncRules.Refuses(Order(false, ["Show"]), View(true)));
        Assert.Equal(ReasonCode.SourceIncomplete, SyncRules.Refuses(Order(true, ["Show"]), View(true)));
        Assert.Equal(ReasonCode.RootScope, SyncRules.Refuses(Order(false, null), View(true)));
        Assert.Equal(ReasonCode.TargetDisconnected, SyncRules.Refuses(Order(false, ["Show"]), View(false)));
    }
}
