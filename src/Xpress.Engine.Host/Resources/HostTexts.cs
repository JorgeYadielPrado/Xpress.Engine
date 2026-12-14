using System.Globalization;
using System.Resources;
using Xpress.Engine.Host.Hosting;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Host;

/// <summary>
/// Los textos del host (<c>Resources/Strings*.resx</c>; el neutro es el inglés), en el idioma del
/// servidor (<see cref="ServerCulture.Current"/>) o en el que se pida. Todo texto que pueda ver el
/// usuario sale de aquí por su clave: notas del registro, errores, «Hoy», consola. Nunca un literal.
/// Lo que venga del engine se traduce con <see cref="CopyEngine.Describe(Exception)"/>.
/// </summary>
internal static class HostTexts
{
    // Solo lectura y sin estado: el lector de recursos, no un ajuste global.
    private static readonly ResourceManager Strings = new("Xpress.Engine.Host.Resources.Strings", typeof(HostTexts).Assembly);

    /// <summary>El texto de una clave en el idioma del servidor.</summary>
    public static string Get(string key) => Text(key, ServerCulture.Current, []);

    /// <summary>El texto de una clave con sus datos (<c>{0}</c>…), en el idioma del servidor.</summary>
    public static string Format(string key, params object?[] args) => Text(key, ServerCulture.Current, args);

    /// <summary>
    /// Un texto que cambia con la cantidad: usa <c>key_One</c> si <paramref name="count"/> es 1 y
    /// <c>key_Other</c> si no. <c>{0}</c> es la cantidad; los demás datos, desde <c>{1}</c>.
    /// </summary>
    public static string Plural(string key, long count, params object?[] args) =>
        Text(key + (count == 1 ? "_One" : "_Other"), ServerCulture.Current, [count, .. args]);

    /// <summary>La clave que una excepción del host guarda en <see cref="Exception.Data"/>: su código.</summary>
    internal const string CodeKey = "Xpress.Engine.Host.Code";

    /// <summary>Un error para la interfaz: el texto de la clave y la clave como código fijo.</summary>
    public static HostError Error(string key, params object?[] args) => new(Format(key, args), key);

    /// <summary>
    /// Una excepción con el texto de la clave que lleva la clave como código (<see cref="HostError.From"/>):
    /// quien la recoja la enseña y decide por el código, nunca por el texto.
    /// </summary>
    public static E Exception<E>(Func<string, E> create, string key, params object?[] args) where E : System.Exception
    {
        var error = create(Format(key, args));
        error.Data[CodeKey] = key;
        return error;
    }

    /// <summary>El texto de una clave en una cultura dada (pruebas, o un idioma distinto al del servidor).</summary>
    public static string In(CultureInfo culture, string key, params object?[] args) => Text(key, culture, args);

    private static string Text(string key, CultureInfo culture, object?[] args)
    {
        var text = Strings.GetString(key, culture) ?? key;   // nunca lanza: si faltara, la clave
        return args.Length == 0 ? text : string.Format(culture, text, args);
    }
}
