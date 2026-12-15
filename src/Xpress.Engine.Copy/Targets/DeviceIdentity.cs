namespace Xpress.Engine.Copy;

/// <summary>
/// Datos opcionales que identifican un dispositivo (en Windows, por ejemplo <c>DeviceId</c>,
/// <c>SerialNumber</c> o <c>VolumeSerial</c>; en Mac o Linux lo que haya, o nada). Los rellena el
/// cliente. Para el engine son textos opacos: no sabe qué significan ni los usa para escribir.
/// Solo los compara para reconocer un dispositivo desconectado que vuelve con otra ruta.
/// Pasa solo datos que distingan de verdad un dispositivo: nunca la etiqueta ni el tamaño.
/// </summary>
public sealed class DeviceIdentity
{
    /// <summary>Sin datos: nunca coincide con otra.</summary>
    public static DeviceIdentity Empty { get; } = new(new Dictionary<string, string>());

    /// <summary>Una identidad con estos datos; se descartan las claves o valores vacíos.</summary>
    public DeviceIdentity(IReadOnlyDictionary<string, string> values)
    {
        Values = values
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Una identidad de pares clave-valor; los valores null no cuentan.</summary>
    public static DeviceIdentity Of(params (string Key, string? Value)[] values) =>
        new(values.Where(v => v.Value is not null).ToDictionary(v => v.Key, v => v.Value!));

    /// <summary>Los datos, sin distinguir mayúsculas en las claves.</summary>
    public IReadOnlyDictionary<string, string> Values { get; }

    /// <summary>No tiene datos.</summary>
    public bool IsEmpty => Values.Count == 0;

    /// <summary>
    /// Mismo dispositivo según sus datos: tienen al menos una clave en común y <b>todas</b> las
    /// claves comunes son iguales. Así, dos memorias con el mismo número de serie pero distinto
    /// <c>VolumeSerial</c> no coinciden.
    /// </summary>
    public bool Matches(DeviceIdentity other)
    {
        var common = 0;
        foreach (var (key, value) in Values)
        {
            if (!other.Values.TryGetValue(key, out var theirs)) continue;
            if (!string.Equals(value, theirs, StringComparison.Ordinal)) return false;
            common++;
        }
        return common > 0;
    }

    /// <inheritdoc/>
    public override string ToString() => IsEmpty ? "(no identity)" : string.Join(", ", Values.Select(kv => $"{kv.Key}={kv.Value}"));
}
