using Xpress.Engine.Copy.Next.Features.Changes;
using Xpress.Engine.Copy.Next.Features.Inventory;
using Xpress.Engine.Copy.Next.Features.AlreadyThere;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Tocar un destino mientras se copia, sin disco: qué rutas valen, qué está ocupado y qué se cuenta.</summary>
public sealed class ChangeRulesTests
{
    private static string P(string path) => path.Replace('/', Path.DirectorySeparatorChar);

    [Theory]
    [InlineData("Show/a.mkv", "Show/a.mkv")]
    [InlineData("Show/", "Show")]
    [InlineData("", null)]
    [InlineData("/Show", null)]
    [InlineData("../fuera", null)]
    [InlineData("Show/../../fuera", null)]
    [InlineData(".", null)]
    [InlineData("Show//a", null)]
    public void Only_paths_inside_the_target(string path, string? expected) =>
        Assert.Equal(expected is null ? null : P(expected), ChangeRules.Normalize(path));

    [Theory]
    [InlineData("Show/a.mkv", true)]
    [InlineData("Show", true)]
    [InlineData("Show/a", false)]
    [InlineData("Sho", false)]
    [InlineData("Show/a.mkv/x", false)]
    public void A_path_is_busy_if_something_goes_to_it_or_inside(string item, bool busy)
    {
        var found = ChangeRules.BusyAt([P(item)], [P("Otra/b.mkv"), P("Show/a.mkv")]);
        Assert.Equal(busy, found is not null);
    }

    [Fact]
    public void Renames_are_followed_in_order()
    {
        (string, string)[] swap = [("a", "tmp"), ("b", "a"), ("tmp", "b")];
        Assert.Equal(("b", "a", "c"), (ChangeRules.After("a", swap), ChangeRules.After("b", swap), ChangeRules.After("c", swap)));
        Assert.Equal(P("Nueva/T1/e.mkv"), ChangeRules.After(P("Show/T1/e.mkv"), [("Show", "Nueva")]));
        Assert.Equal(P("Showy/e.mkv"), ChangeRules.After(P("Showy/e.mkv"), [("Show", "Nueva")]));
    }

    // Se miró el disco, pero mientras tanto llegó otra vez: no se borra de la cuenta lo que sí está.
    [Fact]
    public void What_was_delivered_again_while_looking_still_counts()
    {
        var inventory = new TargetInventory();
        inventory.Deliver("a", 10, "/s/a");
        inventory.Deliver("b", 10, "/s/b");
        var seen = inventory.At(null);
        inventory.Deliver("a", 25, "/s/a");
        Assert.Equal(["b"], inventory.Report(seen, []).Gone.Select(g => g.Path));
        Assert.Equal((1, 25), (inventory.Files, inventory.Bytes));
    }

    [Fact]
    public void Two_files_that_swap_names_are_both_kept()
    {
        var inventory = new TargetInventory();
        inventory.Deliver("a", 10, "/s/a");
        inventory.Deliver("b", 20, "/s/b");
        var seen = inventory.At(null).ToDictionary(p => p.Relative);
        inventory.Report([], [(seen["a"], "b"), (seen["b"], "a")]);
        Assert.Equal([("a", "/s/b"), ("b", "/s/a")], inventory.Sources().Order());
        Assert.Equal((2, 30), (inventory.Files, inventory.Bytes));
    }

    [Fact]
    public void Two_changes_on_the_same_path_end_one_by_one()
    {
        var touched = new TouchedPaths();
        touched.Begin(["Show"]);
        touched.Begin(["Show"]);
        touched.End(["Show"]);
        Assert.True(touched.IsNow(P("Show/a")));
        Assert.False(touched.IsNow(P("Otra/a")));
        touched.End(["Show"]);
        Assert.Equal((false, true, false), (touched.IsNow(P("Show/a")), touched.IsDoubtful(P("Show/a")), touched.IsDoubtful(P("Otra/a"))));
    }
}
