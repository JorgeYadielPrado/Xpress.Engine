using System.Globalization;

namespace Xpress.Engine.Copy.Next;

/// <summary>
/// El idioma del motor. Se puede cambiar mientras copia: lo que se diga después sale en el nuevo; lo ya dicho no cambia.
/// </summary>
internal sealed class Language(CultureInfo? culture)
{
    private volatile CultureInfo _current = culture ?? CultureInfo.InvariantCulture;

    /// <summary>Null al ponerlo vuelve al neutro (inglés).</summary>
    public CultureInfo Current
    {
        get => _current;
        set => _current = value ?? CultureInfo.InvariantCulture;
    }
}
