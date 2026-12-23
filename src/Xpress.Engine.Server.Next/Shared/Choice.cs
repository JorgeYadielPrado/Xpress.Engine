using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Una opción de una lista en la dirección de una petición, escrita como en el JSON: «size». En el contrato sale como la propia lista.</summary>
internal readonly record struct Choice<T>(T Value) : IParsable<Choice<T>> where T : struct, Enum
{
    private static readonly Dictionary<string, T> Names = Enum.GetValues<T>().ToDictionary(v => JsonNamingPolicy.CamelCase.ConvertName(v.ToString()));

    public static implicit operator T(Choice<T> choice) => choice.Value;

    public static Choice<T> Parse(string text, IFormatProvider? provider) => TryParse(text, provider, out var choice) ? choice : throw new FormatException();

    public static bool TryParse([NotNullWhen(true)] string? text, IFormatProvider? provider, out Choice<T> choice)
    {
        var found = Names.TryGetValue(text ?? "", out var value);
        choice = new(value);
        return found;
    }
}
