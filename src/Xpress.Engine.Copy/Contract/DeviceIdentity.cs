namespace Xpress.Engine.Copy;

/// <summary>
/// Datos opcionales que identifican un dispositivo (en Windows, por ejemplo <c>DeviceId</c>,
/// <c>SerialNumber</c> o <c>VolumeSerial</c>). Los da el cliente; para el motor son textos opacos que
/// solo compara para reconocer un dispositivo desconectado que vuelve en otra ruta sin marca. Nunca la
/// etiqueta ni el tamaño: solo datos que distingan de verdad un dispositivo.
/// </summary>
internal sealed class DeviceIdentity
{
    /// <summary>Sin datos: nunca coincide con otra.</summary>
    public static DeviceIdentity Empty { get; } = new([]);

    private DeviceIdentity(Dictionary<string, string> values) => Values = values;

    /// <summary>Una identidad de pares clave-valor; las claves o valores vacíos no cuentan.</summary>
    public static DeviceIdentity Of(params (string Key, string? Value)[] values) => new(values
        .Where(v => !string.IsNullOrWhiteSpace(v.Key) && !string.IsNullOrWhiteSpace(v.Value))
        .ToDictionary(v => v.Key, v => v.Value!, StringComparer.OrdinalIgnoreCase));

    /// <summary>La identidad de una sesión guardada.</summary>
    public static DeviceIdentity From(IReadOnlyDictionary<string, string> values) => Of([.. values.Select(v => (v.Key, (string?)v.Value))]);

    /// <summary>Los datos, sin distinguir mayúsculas en las claves.</summary>
    public IReadOnlyDictionary<string, string> Values { get; }

    public bool IsEmpty => Values.Count == 0;

    /// <summary>
    /// El mismo dispositivo según sus datos: al menos una clave en común y <b>todas</b> las comunes iguales.
    /// Dos memorias con el mismo número de serie y distinto <c>VolumeSerial</c> no coinciden.
    /// </summary>
    public bool Matches(DeviceIdentity other)
    {
        var common = 0;
        foreach (var (key, value) in Values)
        {
            if (!other.Values.TryGetValue(key, out var theirs))
            {
                continue;
            }

            if (!string.Equals(value, theirs, StringComparison.Ordinal))
            {
                return false;
            }

            common++;
        }
        return common > 0;
    }

    public override string ToString() => IsEmpty ? "(no identity)" : string.Join(", ", Values.Select(kv => $"{kv.Key}={kv.Value}"));
}
