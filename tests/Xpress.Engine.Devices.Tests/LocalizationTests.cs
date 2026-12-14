using System.Collections;
using System.Globalization;
using System.Resources;
using System.Text.RegularExpressions;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices.Tests;

/// <summary>
/// Los textos de Devices salen de sus recursos en el idioma pedido, y los errores del celular llevan
/// una razón del engine (con su código), que el engine traduce a su idioma.
/// </summary>
public sealed partial class LocalizationTests
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    [Fact]
    public void Both_languages_have_the_same_keys_and_placeholders()
    {
        var english = Entries(CultureInfo.InvariantCulture);
        var spanish = Entries(Spanish);
        Assert.NotEmpty(english);
        Assert.Equal(english.Keys.Order(StringComparer.Ordinal), spanish.Keys.Order(StringComparer.Ordinal));
        foreach (var (key, text) in english)
            Assert.True(Placeholders(text).SetEquals(Placeholders(spanish[key])), $"Marcadores distintos en {key}");
    }

    [Fact]
    public void Texts_follow_the_culture()
    {
        Assert.Equal("Not responding", DeviceTexts.Get("ShareNotResponding", CultureInfo.InvariantCulture));
        Assert.Equal("No responde", DeviceTexts.Get("ShareNotResponding", Spanish));
        Assert.Equal("Phone", DeviceTexts.Get("PhoneDefaultName", CultureInfo.InvariantCulture));
        Assert.Equal("Celular", DeviceTexts.Get("PhoneDefaultName", Spanish));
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
        provider.Culture = Spanish;   // en caliente
        Assert.Equal("No responde", provider.Status().Single().Error);
    }

    [Fact]
    public void Phone_errors_carry_an_engine_reason_with_their_data()
    {
        var error = EngineErrors.Reason(m => new FileNotFoundException(m), ReasonCode.PhoneItemMissing, "DCIM/a.jpg");
        Assert.IsType<FileNotFoundException>(error);   // el tipo se conserva: el engine lo clasifica igual
        Assert.Equal(ReasonCode.PhoneItemMissing, EngineErrors.ReasonOf(error));
        Assert.Equal(["DCIM/a.jpg"], EngineErrors.ArgsOf(error));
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
