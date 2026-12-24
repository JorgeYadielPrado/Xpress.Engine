using System.Text.Json;
using System.Text.RegularExpressions;

namespace Xpress.Engine.Server.Shared.Errors;

/// <summary>Qué datos de una petición están mal. Lo que hace falta lo dice el tipo de la petición, y lo comprueba el lector de JSON.</summary>
internal static partial class BadFields
{
    /// <summary>Cada dato con lo que le pasa; <c>null</c> si el fallo no es de un dato (no hay cuerpo, o no es JSON).</summary>
    public static IReadOnlyDictionary<string, string>? Of(BadHttpRequestException error, ServerTexts texts)
    {
        if (error.InnerException is not JsonException json)
        {
            return null;
        }

        if (json.Path is { } path && path.StartsWith("$.", StringComparison.Ordinal))
        {
            return new Dictionary<string, string> { [path[2..]] = texts.Text(FieldProblem.FieldInvalid) };
        }
        // Los que faltan solo vienen en el mensaje. El separador depende del idioma. Si un día cambia, la app se queda sin el detalle, no sin el error.
        var missing = MissingList().Match(json.Message).Groups[1].Captures;
        return missing.Count == 0 ? null : missing.ToDictionary(m => m.Value, _ => texts.Text(FieldProblem.FieldMissing));
    }

    [GeneratedRegex(@"missing required properties including: (?:'([^']+)'[^']*)+")]
    private static partial Regex MissingList();
}
