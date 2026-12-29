using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Convert.Saving;

/// <summary>Cómo se escribe lo que se guarda: los nombres, por su nombre y con sus tildes.</summary>
internal static class SavedJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}
