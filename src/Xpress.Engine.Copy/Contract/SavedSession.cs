using System.Text.Json;
using System.Text.Json.Serialization;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy;

/// <summary>
/// Una sesión guardada: lo que cada destino tiene y lo que le falta, lo que se estaba moviendo y lo tirado sin recorrer aún. El motor la
/// escribe solo mientras copia (<see cref="EngineOptions.JournalPath"/>) para seguir tras cerrar o tras un
/// apagón (<see cref="CopyEngine.RestoreAsync"/>); también sirve para guardarla con nombre y cargarla otro día.
/// </summary>
internal sealed record SavedSession(DateTimeOffset SavedAt, IReadOnlyList<SavedTarget> Targets, IReadOnlyList<SavedMove> Moves, IReadOnlyList<SavedDrop> Drops)
{
    private static readonly JsonSerializerOptions _json = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>
    /// Ficheros sin copiar (pendientes, fallidos y que no cabían) en todos los destinos. De lo que aún no se recorrió
    /// (<see cref="Drops"/>) no se sabe.
    /// </summary>
    [JsonIgnore]
    public int Files => Targets.Sum(t => t.Pending.Count + t.Failed.Count + t.NoRoom.Count);

    /// <summary>Bytes sin copiar en todos los destinos.</summary>
    [JsonIgnore]
    public long Bytes => Targets.Sum(t => t.Pending.Sum(f => f.Length) + t.Failed.Sum(f => f.Length) + t.NoRoom.Sum(f => f.Length));

    /// <summary>Queda algo por hacer. Si no, solo sirve para reconocer los discos con lo que se les copió.</summary>
    [JsonIgnore]
    public bool Unfinished => Files > 0 || Moves.Count > 0 || Drops.Count > 0;

    /// <summary>
    /// Lee una sesión. Null si no existe o está dañada: nunca lanza por eso. Si está dañada la que guardaba el motor mientras copiaba,
    /// vale la de justo antes: lo copiado entre las dos se reconoce al seguir.
    /// </summary>
    public static SavedSession? Read(string path) => !File.Exists(path) ? null : ReadOne(path) ?? ReadOne(Previous(path));

    /// <summary>Dónde queda la de antes al guardar otra encima.</summary>
    private static string Previous(string path) => path + ".old";

    private static SavedSession? ReadOne(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = File.OpenRead(path);
            var session = JsonSerializer.Deserialize<SavedSession>(stream, _json);
            return session is { Targets: not null, Moves: not null, Drops: not null }
                && session.Targets.All(t => t is { Root: not null, Config: not null, Identity: not null, Delivered: not null, Pending: not null, Failed: not null, NoRoom: not null })
                && session.Moves.All(m => m is { Source: not null, Options: not null, Legs: not null })
                && session.Drops.All(d => d is { Paths: not null, Targets: not null, Options: not null }) ? session : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>La escribe entera o nada: a un temporal asegurado en el disco, y se renombra. Un apagón deja la anterior.</summary>
    public void Write(string path)
    {
        var temp = WriteAside(path, null);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Igual, y deja la de antes al lado por si esta se daña.</summary>
    internal void WriteKeepingPrevious(string path, IDiskFiles disk)
    {
        var temp = WriteAside(path, disk);
        try
        {
            if (File.Exists(path))
            {
                File.Replace(temp, path, Previous(path));
                return;
            }
            File.Delete(Previous(path));   // sin la suya delante, es de otra vez
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Este disco no sabe dejar la de antes. Lo que importa es que quede la nueva.
        }
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Quita la sesión y la de antes.</summary>
    internal static void Delete(string path)
    {
        File.Delete(path);   // primero esta: la de antes sola no vale
        File.Delete(Previous(path));
    }

    /// <param name="disk">Cómo se asegura en el disco; null, del modo más estricto.</param>
    private string WriteAside(string path, IDiskFiles? disk)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, this, _json);
            stream.Flush(flushToDisk: disk is null);
            disk?.Flush(stream.SafeFileHandle);
        }
        return temp;
    }
}

/// <summary>Un destino de una sesión guardada.</summary>
/// <param name="Session">La de su marca.</param>
/// <param name="Root">Dónde estaba.</param>
/// <param name="HadMarker">Llegó a tener su marca: solo se le reconoce por ella.</param>
/// <param name="Delivered">Lo que la sesión dejó en él.</param>
/// <param name="Pending">Lo que falta, en orden.</param>
/// <param name="Failed">Lo que falló por un error definitivo: vuelve como fallido, y se reintenta a mano.</param>
/// <param name="NoRoom">Lo que no cabía, en orden.</param>
/// <param name="CopiedAndGone">Rutas que la sesión copió y ya no están: volver a copiarlas no es una entrega nueva.</param>
/// <param name="Kind">Qué dispositivo es.</param>
/// <param name="Labels">Lo que el cliente anotó de él (<see cref="CopyTarget.SetLabels"/>).</param>
/// <param name="Uuid">Qué aparato es: con él se le reconoce al volver. Null, no lo lleva.</param>
internal sealed record SavedTarget(
    Guid Session,
    string Root,
    TargetConfig Config,
    IReadOnlyDictionary<string, string> Identity,
    string? Alias,
    bool HadMarker,
    IReadOnlyList<SavedFile> Delivered,
    IReadOnlyList<SavedFile> Pending,
    IReadOnlyList<SavedFile> Failed,
    IReadOnlyList<SavedFile> NoRoom,
    IReadOnlyList<string>? CopiedAndGone = null,
    DeviceKind Kind = DeviceKind.Disk,
    IReadOnlyDictionary<string, string>? Labels = null,
    Guid? Uuid = null);

/// <summary>Un fichero de una sesión guardada: de dónde sale y su ruta dentro del destino.</summary>
/// <param name="LastWriteUtc">La fecha del origen cuando se tiró, si se sabe.</param>
/// <param name="Volume">La raíz del volumen del origen, si se sabe: si no está, el fichero espera a que vuelva.</param>
/// <param name="Code">Por qué falló, si falló.</param>
internal sealed record SavedFile(string Source, string Path, long Length, DateTime? LastWriteUtc = null, string? Volume = null, ReasonCode? Code = null);

/// <summary>Un origen que se estaba moviendo, tal como era al tirarlo.</summary>
internal sealed record SavedMove(string Source, long Length, DateTime LastWriteUtc, string Volume, string? Drop, MoveOptions Options, IReadOnlyList<SavedLeg> Legs);

/// <summary>Un destino de un origen que se movía: el de esa sesión, y si ya lo tenía.</summary>
internal sealed record SavedLeg(Guid Session, string Path, bool Done);

/// <summary>Algo tirado que aún no estaba entero en la cola, tal como se tiró. Al seguir se recorre otra vez.</summary>
internal sealed record SavedDrop(IReadOnlyList<string> Paths, IReadOnlyList<SavedDropTarget> Targets, CopyOptions Options);

/// <summary>Un destino de algo tirado: el de esa sesión, y con qué estructura.</summary>
internal sealed record SavedDropTarget(Guid Session, Structure Structure);

/// <summary>
/// Dónde guarda el motor su sesión mientras copia. Lo llama fuera de la copia, de uno en uno; si lanza un error
/// de disco, lo vuelve a intentar más tarde.
/// </summary>
internal interface IJournalStore
{
    /// <summary>La guarda en lugar de la anterior. Tiene que ser atómico: o la nueva, o la anterior entera.</summary>
    public void Save(SavedSession session);

    /// <summary>No hay nada que recordar.</summary>
    public void Clear();
}

/// <summary>De serie: un fichero.</summary>
internal sealed class FileJournalStore(string path, IDiskFiles disk) : IJournalStore
{
    public void Save(SavedSession session) => session.WriteKeepingPrevious(path, disk);

    public void Clear() => SavedSession.Delete(path);
}
