namespace Xpress.Engine.Copy;

/// <summary>
/// Datos opcionales que identifican un dispositivo (en Windows, por ejemplo <c>DeviceId</c>,
/// <c>SerialNumber</c> o <c>VolumeSerial</c>). Los da el cliente; para el motor son textos opacos que
/// solo compara para reconocer un dispositivo desconectado que vuelve en otra ruta sin marca. Nunca la
/// etiqueta ni el tamaño: solo datos que distingan de verdad un dispositivo.
/// </summary>
internal sealed class DeviceIdentity
{
    /// <summary>
    /// La clave de un dato que solo tiene ese aparato, el mismo siempre y en cualquier puerto (el número de serie de un celular, con su
    /// almacén). Quien la da asegura que no hay otro igual: si no trae marca, basta con ella, sin buscar ficheros suyos.
    /// </summary>
    public const string Unique = "unique";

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

    /// <summary>Trae un dato que solo tiene él.</summary>
    public bool IsUnique => Values.ContainsKey(Unique);

    /// <summary>Es ese aparato, con certeza.</summary>
    public bool IsSurely(DeviceIdentity other) =>
        Values.TryGetValue(Unique, out var mine) && other.Values.TryGetValue(Unique, out var theirs) && string.Equals(mine, theirs, StringComparison.Ordinal);

    private const string _disk = "DiskSerial";

    /// <summary>Lo que dice qué volumen es: cambia al formatearlo.</summary>
    private static readonly string[] _volume = ["VolumeSerial", "VolumeUUID"];

    /// <summary>Se sabe qué volumen es.</summary>
    public bool HasVolume => _volume.Any(Values.ContainsKey);

    /// <summary>El mismo volumen del mismo aparato: uno solo de los dos números puede repetirse, los dos juntos no.</summary>
    public bool IsSameDisk(DeviceIdentity other) => IsSame(_disk, other) == true && _volume.Any(v => IsSame(v, other) == true);

    /// <summary>Es otro volumen, con certeza: lo que lleve escrito se lo copiaron.</summary>
    public bool IsAnotherVolume(DeviceIdentity other) => _volume.Any(v => IsSame(v, other) == false);

    /// <summary>Null, no lo dicen los dos.</summary>
    private bool? IsSame(string key, DeviceIdentity other) =>
        Values.TryGetValue(key, out var mine) && other.Values.TryGetValue(key, out var theirs) ? string.Equals(mine, theirs, StringComparison.Ordinal) : null;

    /// <summary>
    /// El mismo dispositivo según sus datos: al menos una clave en común y <b>todas</b> las comunes iguales.
    /// Dos memorias con el mismo número de serie y distinto <c>VolumeSerial</c> no coinciden. Si los dos traen <see cref="Unique"/>, decide ella sola.
    /// </summary>
    public bool Matches(DeviceIdentity other)
    {
        if (IsUnique && other.IsUnique)
        {
            return IsSurely(other);
        }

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
