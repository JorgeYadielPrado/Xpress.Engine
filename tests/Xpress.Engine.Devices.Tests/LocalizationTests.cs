using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// Los textos de Devices salen de sus recursos en el idioma pedido, y los errores del celular dicen además cuál es.
/// </summary>
public sealed partial class LocalizationTests
{
    private static readonly CultureInfo _spanish = CultureInfo.GetCultureInfo("es");

    [Fact]
    public void Both_languages_have_the_same_keys_and_placeholders()
    {
        var english = Entries(CultureInfo.InvariantCulture);
        var spanish = Entries(_spanish);
        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), spanish.Keys.Order(StringComparer.Ordinal));
        foreach (var (key, text) in english)
        {
            Assert.True(Placeholders(text).SetEquals(Placeholders(spanish[key])), $"Marcadores distintos en {key}");
        }
    }

    [Fact]
    public void Texts_follow_the_culture()
    {
        Assert.Equal("Not responding", DeviceTexts.Get("ShareNotResponding", CultureInfo.InvariantCulture));
        Assert.Equal("No responde", DeviceTexts.Get("ShareNotResponding", _spanish));
        Assert.Equal("Phone", DeviceTexts.Get("PhoneDefaultName", CultureInfo.InvariantCulture));
        Assert.Equal("Celular", DeviceTexts.Get("PhoneDefaultName", _spanish));
    }

    [Fact]
    public async Task A_share_that_does_not_respond_says_so_in_the_chosen_language()
    {
        var missing = Path.Combine(Path.GetTempPath(), "xshares", Guid.NewGuid().ToString("N"), "Apagado");
        var provider = new NetworkShareProvider(missing) { Culture = CultureInfo.InvariantCulture };
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (provider.Status().Single().CheckedUtc is null)
        {
            provider.List();
            Assert.True(DateTime.UtcNow < deadline, "La carpeta no se revisó.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        Assert.Equal("Not responding", provider.Status().Single().Error);
        provider.Culture = _spanish;   // en caliente
        Assert.Equal("No responde", provider.Status().Single().Error);
    }

    [Fact]
    public void Phone_errors_say_what_happened_in_text_and_in_code()
    {
        foreach (var culture in new[] { CultureInfo.InvariantCulture, _spanish })
        {
            Assert.All(Enum.GetNames<PhoneProblem>(), name => Assert.NotEqual(name, DeviceTexts.Get(name, culture)));
        }

        var error = DeviceTexts.Error(m => new FileNotFoundException(m), PhoneProblem.PhoneItemMissing, "DCIM/a.jpg");
        Assert.Equal(PhoneProblem.PhoneItemMissing, DeviceTexts.ProblemOf(error));
        Assert.Contains("DCIM/a.jpg", error.Message);
        Assert.Null(DeviceTexts.ProblemOf(new IOException()));
    }

    private static Dictionary<string, string> Entries(CultureInfo culture)
    {
        var manager = new ResourceManager("Xpress.Engine.Devices.Resources.Strings", typeof(DeviceTexts).Assembly);
        var set = manager.GetResourceSet(culture, createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException($"No hay recursos para {culture.Name}.");
        return set.Cast<DictionaryEntry>().ToDictionary(e => (string)e.Key, e => (string)e.Value!, StringComparer.Ordinal);
    }

    private static HashSet<string> Placeholders(string text) => [.. Placeholder().Matches(text).Select(m => m.Value)];

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();
}
