using System.Globalization;

namespace Xpress.Engine.Host.Hosting;

/// <summary>
/// El idioma del servidor: el de las notas del registro, los errores HTTP, «Hoy» y lo que publica el
/// engine (<see cref="EngineOptions.Culture"/>). Sale del ajuste <c>Language</c> (por defecto
/// español, el de la app) y se cambia en caliente con él. No se toca la cultura del proceso: eso es
/// cosa del ejecutable (<c>xpress-engine-server</c>). Lo ya publicado no cambia de idioma.
/// </summary>
public static class ServerCulture
{
    /// <summary>El español, idioma por defecto del servidor.</summary>
    public static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es");

    /// <summary>Los idiomas que tiene el servidor (los de sus <c>Resources/Strings*.resx</c>).</summary>
    public static readonly string[] Languages = ["es", "en"];

    private static volatile CultureInfo _current = Spanish;

    /// <summary>El idioma actual del servidor.</summary>
    public static CultureInfo Current
    {
        get => _current;
        set => _current = value ?? Spanish;
    }

    /// <summary>La cultura de un idioma del ajuste; uno desconocido cae en español.</summary>
    public static CultureInfo Of(string? language) =>
        language is { Length: > 0 } && Languages.Contains(language, StringComparer.OrdinalIgnoreCase)
            ? CultureInfo.GetCultureInfo(language.ToLowerInvariant())
            : Spanish;
}
