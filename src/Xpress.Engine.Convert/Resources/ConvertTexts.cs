using System.Globalization;
using System.Resources;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Convert;

/// <summary>Los textos de esta librería (<c>Resources/Strings*.resx</c>; el neutro es el inglés).</summary>
internal static class ConvertTexts
{
    // Solo lectura y sin estado: el lector de recursos, no un ajuste global.
    private static readonly ResourceManager _strings = new("Xpress.Engine.Convert.Resources.Strings", typeof(ConvertTexts).Assembly);

    /// <summary>Por qué no se pudo, dicho para quien lo usa.</summary>
    public static string Of(ConvertProblem problem, CultureInfo culture) => Text(problem.ToString(), culture);

    public static string Of(CarryProblem problem, CultureInfo culture) => Text(problem.ToString(), culture);

    private static string Text(string key, CultureInfo culture) => _strings.GetString(key, culture) ?? key;
}
