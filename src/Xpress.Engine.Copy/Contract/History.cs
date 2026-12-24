using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Copy;

/// <summary>Qué pasó con un fichero, en el historial.</summary>
internal enum HistoryEvent
{
    /// <summary>Se copió entero a su destino. Con <see cref="ReasonCode.CopiedOutside"/>, lo copió otro programa.</summary>
    Copied,

    /// <summary>Falló del todo.</summary>
    Failed,

    /// <summary>Ya no está en el destino: lo quitó una tirada (espejo, sincronizar, diferencias), la app u otro (<see cref="ReasonCode.DeletedOutside"/>).</summary>
    Deleted,

    /// <summary>Está en otra ruta del destino. <see cref="HistoryEntry.Source"/> es la de antes.</summary>
    Moved,
}

/// <summary>Una línea del historial. Qué hacer con ella (estadísticas, cobros) lo decide el cliente.</summary>
/// <param name="At">Cuándo terminó.</param>
/// <param name="Session">La sesión del destino (la de su marca): agrupa lo de un mismo dispositivo.</param>
/// <param name="Root">Dónde estaba el destino.</param>
/// <param name="Device">Los datos del dispositivo que dio el cliente (<see cref="DeviceIdentity"/>).</param>
/// <param name="Labels">Lo que el cliente quiso anotar de él (<see cref="CopyTarget.SetLabels"/>).</param>
/// <param name="Path">Su ruta dentro del destino.</param>
/// <param name="Source">La ruta completa del origen (de lo movido, la de antes en el destino).</param>
/// <param name="IsRecopy">Esa ruta ya se había copiado a ese destino en la sesión: no es una entrega nueva.</param>
/// <param name="Ms">Lo que tardó en copiarse (0: no se sabe).</param>
/// <param name="Reason">Por qué falló, o que lo hizo otro programa, en el idioma del motor.</param>
/// <param name="Code">Lo mismo, para decidir sin mirar el texto.</param>
internal sealed record HistoryEntry(
    DateTimeOffset At,
    HistoryEvent Event,
    Guid Session,
    string Root,
    IReadOnlyDictionary<string, string> Device,
    IReadOnlyDictionary<string, string> Labels,
    string Path,
    string Source,
    long Size,
    bool IsRecopy = false,
    long Ms = 0,
    string? Reason = null,
    ReasonCode? Code = null);

/// <summary>
/// Dónde va el historial. De serie, un fichero por día (<see cref="EngineOptions.HistoryDir"/>). Se llama en mitad de
/// la copia: vuelve al momento (encolar y escribir en otro hilo) y no lanza.
/// </summary>
internal interface IHistorySink
{
    public void Write(HistoryEntry entry);
}

/// <summary>El historial de serie en el disco: un fichero por día, con una línea por entrada. Solo se añade.</summary>
internal static class DayHistory
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>El fichero de un día (local).</summary>
    public static string PathOf(string dir, DateOnly day) => Path.Combine(dir, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");

    /// <summary>Lo de un día, en orden. Una línea que un corte dejó a medias se salta.</summary>
    public static IReadOnlyList<HistoryEntry> Read(string dir, DateOnly day)
    {
        var path = PathOf(dir, day);
        if (!File.Exists(path))
        {
            return [];
        }

        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var entries = new List<HistoryEntry>();
        while (reader.ReadLine() is { } line)
        {
            if (Parse(line) is { } entry)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    private static HistoryEntry? Parse(string line)
    {
        if (line.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<HistoryEntry>(line, Json) is { Path: not null, Source: not null, Root: not null } entry
                ? entry with { Device = entry.Device ?? new Dictionary<string, string>(), Labels = entry.Labels ?? new Dictionary<string, string>() } : null;
        }
        catch (JsonException) { return null; }   // a medias
    }
}
