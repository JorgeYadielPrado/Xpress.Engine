using Xpress.Engine.Copy.Next.Features.Readers;

namespace Xpress.Engine.Copy.Next.Tests.Features;

/// <summary>Qué carpeta de otro disco tiene lo mismo (<see cref="MatchRules"/>), sin disco.</summary>
public sealed class MatchRulesTests
{
    [Fact]
    public void The_common_folder_and_the_ones_above_up_to_the_disk() =>
        Assert.Equal(["/v/D/Series/A", "/v/D/Series", "/v/D"], MatchRules.Above(["/v/D/Series/A/T1/x", "/v/D/Series/A/T2/y"], "/v/D"));

    // A y AB comparten letras, no carpeta.
    [Fact]
    public void Names_that_start_alike_are_not_the_same_folder() =>
        Assert.Equal("/v/D", MatchRules.Above(["/v/D/A/x", "/v/D/AB/y"], "/v/D")[0]);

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
        Assert.Equal(newFrom is null ? null : new FolderPair(newFrom, newTo!), MatchRules.Follow(new(helped, helper), new(from, to)));
}
