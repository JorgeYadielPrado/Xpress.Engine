using System.Globalization;
using System.Resources;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Devices;

/// <summary>
/// Los textos propios de esta librería (<c>Resources/Strings*.resx</c>; el neutro es el inglés). Los
/// errores de copia (MTP) no van aquí: llevan una razón del engine (<see cref="Copy.EngineErrors"/>)
/// y el engine los traduce a su idioma.
/// </summary>
internal static class DeviceTexts
{
    // Solo lectura y sin estado: el lector de recursos, no un ajuste global.
    private static readonly ResourceManager Strings = new("Xpress.Engine.Devices.Resources.Strings", typeof(DeviceTexts).Assembly);

    /// <summary>El texto de una clave en esa cultura (null: la de la interfaz del hilo).</summary>
    public static string Get(string key, CultureInfo? culture) =>
        Strings.GetString(key, culture ?? CultureInfo.CurrentUICulture) ?? key;   // nunca lanza: si faltara, la clave

    /// <summary>El texto de una clave con sus marcadores rellenos, en esa cultura.</summary>
    public static string Format(string key, CultureInfo? culture, params object?[] args) =>
        string.Format(culture ?? CultureInfo.CurrentUICulture, Get(key, culture), args);
}
