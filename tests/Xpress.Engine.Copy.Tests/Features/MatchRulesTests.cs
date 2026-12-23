using Xpress.Engine.Copy.Features.Readers;

namespace Xpress.Engine.Copy.Tests.Features;

/// <summary>Qué carpeta de otro disco tiene lo mismo (<see cref="MatchRules"/>), sin disco.</summary>
public sealed class MatchRulesTests
{
    /// <summary>Con las barras del sistema, como las rutas de verdad.</summary>
    private static string Here(string path) => path.Replace('/', Path.DirectorySeparatorChar);

    [Fact]
    public void The_common_folder_and_the_ones_above_up_to_the_disk() =>
        Assert.Equal([Here("/v/D/Series/A"), Here("/v/D/Series"), Here("/v/D")], MatchRules.Above([Here("/v/D/Series/A/T1/x"), Here("/v/D/Series/A/T2/y")], Here("/v/D")));

    // A y AB comparten letras, no carpeta.
    [Fact]
    public void Names_that_start_alike_are_not_the_same_folder() =>
        Assert.Equal(Here("/v/D"), MatchRules.Above([Here("/v/D/A/x"), Here("/v/D/AB/y")], Here("/v/D"))[0]);

    [Fact]
    public void The_chosen_folder_goes_first_then_the_ones_with_the_same_name() =>
        Assert.Equal([new("/D/A", "/G"), new("/D", "/G"), new("/D/A", "/G/x/A"), new("/D/A", "/G/x"), new("/D/A", "/G/x/A")],
            MatchRules.Candidates(["/D/A", "/D"], "/G", ["/G/x", "/G/x/A"]));

    // H ayudaba a D, y D se cambia por G: H tiene que ayudar a G con lo mismo.
    [Theory]
    [InlineData("/D/A", "/H/A", "/D/A", "/G/A", "/G/A", "/H/A")]
    [InlineData("/D", "/H", "/D/A", "/G/copia", "/G/copia", "/H/A")]
    [InlineData("/D/A", "/H/A", "/D", "/G", "/G/A", "/H/A")]
    [InlineData("/D/A", "/H/A", "/D/B", "/G/B", null, null)]
    public void A_helper_follows_the_disk_it_helps(string helped, string helper, string from, string to, string? newFrom, string? newTo) =>
        Assert.Equal(newFrom is null ? null : new FolderPair(Here(newFrom), Here(newTo!)), MatchRules.Follow(new(Here(helped), Here(helper)), new(Here(from), Here(to))));
}
