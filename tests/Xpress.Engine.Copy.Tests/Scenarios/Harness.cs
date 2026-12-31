namespace Xpress.Engine.Copy.Tests.Scenarios;

// Los escenarios se escriben con este vocabulario, que no es la API del motor: lo que un usuario hace y lo que ve. Quien lo traduce es
// EngineUnderTest; si la API cambia, cambia él y no los escenarios.

/// <summary>Cómo se crea el motor para un escenario.</summary>
public sealed record EngineSetup
{
    /// <summary>Copiar también los ficheros vacíos (por defecto se omiten con su razón).</summary>
    public bool CopyEmptyFiles { get; init; }

    /// <summary>Si se da, todas las rutas de origen se consideran de un volumen con esta raíz (hace de «E:»).</summary>
    public string? VolumeRoot { get; init; }

    /// <summary>Si se da, el volumen de cada ruta de origen (manda sobre <see cref="VolumeRoot"/>).</summary>
    public Func<string, string>? VolumeOf { get; init; }

    /// <summary>El trozo compartido (null: el del motor, 7 MB).</summary>
    public int? SharedChunk { get; init; }

    /// <summary>La memoria (null: la del motor por defecto).</summary>
    public MemorySetup? Memory { get; init; }

    /// <summary>Lo que se mira o se frena antes de cada lectura y escritura de datos.</summary>
    public IoTap? Tap { get; init; }

    /// <summary>Lotes del recorrido.</summary>
    public int? PlanBatch { get; init; }

    /// <summary>Plazo de cada operación de disco; null deja el del motor.</summary>
    public TimeSpan? StallTimeout { get; init; }

    /// <summary>Cuánto puede tardar un destino en contestar antes de avisar.</summary>
    public TimeSpan? SlowAfter { get; init; }

    /// <summary>Cada cuánto se mira un origen caído; null deja el del motor.</summary>
    public TimeSpan? SourceProbeEvery { get; init; }

    /// <summary>Desenchufar a voluntad: con la raíz de un destino, true mientras su dispositivo «no está».</summary>
    public Func<string, bool>? Unplugged { get; init; }

    /// <summary>Dónde guarda el motor su sesión mientras copia (null: no la guarda).</summary>
    public string? JournalPath { get; init; }

    /// <summary>Carpeta del historial (null: no se guarda).</summary>
    public string? HistoryDir { get; init; }

    /// <summary>La papelera: recibe cada ruta que se quita (si lanza, no se quitó). Null, el motor no tiene.</summary>
    public Action<string>? RecycleBin { get; init; }

    /// <summary>El espacio libre de cada raíz (null: el del sistema); su respuesta null es «no se sabe».</summary>
    public Func<string, long?>? FreeSpace { get; init; }

    /// <summary>Cada cuánto se mira si ya hay sitio para lo que no cupo; null deja el del motor.</summary>
    public TimeSpan? FreeSpaceInterval { get; init; }

    /// <summary>Cuánto se vigila un destino tras un error antes de contar el intento; null deja el del motor.</summary>
    public TimeSpan? DeviceProbeWindow { get; init; }
}

/// <summary>La memoria de un escenario (los valores sueltos, sin preset).</summary>
public sealed record MemorySetup
{
    /// <summary>Los rápidos se adelantan (por defecto, acotado).</summary>
    public bool Throughput { get; init; }

    public long? SharedRam { get; init; }
    public long ProcessRam { get; init; } = 512L * 1024 * 1024;
    public long ExtraRam { get; init; } = 256L * 1024 * 1024;
    public long KeepFreeRam { get; init; } = 1024L * 1024 * 1024;
    public bool LimitRam { get; init; }

    /// <summary>Búferes en memoria nativa.</summary>
    public bool Native { get; init; }

    /// <summary>La RAM libre que ve el motor (null: la del sistema).</summary>
    public long? FreeRam { get; init; }
}

/// <summary>Ganchos de E/S: antes de leer un trozo del origen y antes de escribir uno en un destino.</summary>
public sealed class IoTap
{
    private int _reads, _writes;

    public Func<Task>? BeforeRead { get; init; }

    /// <summary>Antes de leer un trozo, con el fichero del que se lee (después de <see cref="BeforeRead"/>).</summary>
    public Func<string, Task>? BeforeReadOf { get; init; }
    public Func<Task>? BeforeWrite { get; init; }

    /// <summary>Antes de cada escritura, con la raíz del destino que escribe (después de <see cref="BeforeWrite"/>).</summary>
    public Func<string, Task>? BeforeWriteTo { get; init; }

    /// <summary>Antes de asegurar en el disco un destino, al mover.</summary>
    public Action<string>? BeforeSecure { get; init; }

    public int Reads => Volatile.Read(ref _reads);
    public int Writes => Volatile.Read(ref _writes);

    public async Task ReadAsync(string path)
    {
        Interlocked.Increment(ref _reads);
        if (BeforeRead is { } before)
        {
            await before();
        }

        if (BeforeReadOf is { } of)
        {
            await of(path);
        }
    }

    public async Task WriteAsync(string root)
    {
        Interlocked.Increment(ref _writes);
        if (BeforeWrite is { } before)
        {
            await before();
        }

        if (BeforeWriteTo is { } to)
        {
            await to(root);
        }
    }
}

/// <summary>Cómo se configura un destino.</summary>
public sealed record TargetSetup
{
    /// <summary>Con su propio lector y escritor (por defecto, el lector compartido del volumen).</summary>
    public bool Isolated { get; init; }

    /// <summary>Escribe sin la caché del sistema.</summary>
    public bool Unbuffered { get; init; }

    /// <summary>El trozo y la RAM de uno aislado (null: 2 MB y 200 MB).</summary>
    public (int Chunk, long Ram)? IsolatedRead { get; init; }

    /// <summary>Los pequeños por el lector compartido (por defecto, cada destino copia los suyos).</summary>
    public bool SmallFilesShared { get; init; }

    /// <summary>Por debajo de este tamaño un fichero es pequeño (null: el valor por defecto).</summary>
    public long? SmallFileLimit { get; init; }

    /// <summary>Sin marca de sesión en su raíz (por defecto, se deja).</summary>
    public bool NoSessionMarker { get; init; }

    /// <summary>Lo que no cabe solo entra cuando se pide (por defecto, solo).</summary>
    public bool ManualNoRoom { get; init; }

    /// <summary>Lo que no cabe se descarta (por defecto, espera).</summary>
    public bool DropNoRoom { get; init; }

    /// <summary>Datos del dispositivo (clave, valor): sin marca, lo reconocen si vuelve en otra ruta.</summary>
    public IReadOnlyList<(string Key, string Value)>? Identity { get; init; }
}

/// <summary>Dónde queda en el destino lo que se tira.</summary>
public enum Layout { Preserve, KeepFolder, NoStructure, TopFolder, OnlyFiles, CustomFolder }

/// <summary>Cómo va una tirada.</summary>
public sealed record JobShown(int Files, long Bytes, int FilesSettled, long BytesSettled, long Writing, bool IsPlanned, bool IsFinished, double Percent);

/// <summary>Un destino en la foto del motor.</summary>
public sealed record Shown(int FilesDone, long BytesDone, int FilesTotal, long BytesTotal, int FilesReplacing, int FilesFailed, int Cancelled, int Recopied,
    long ProgressDone, long ProgressTotal, double Percent, long BytesRemaining, long? Free, long? FreeAfter, int NoRoomFiles, bool Paused, bool Connected, string? Alias,
    double Average, double Current, TimeSpan Working, IReadOnlyList<(long Written, long Length)> Running);

/// <summary>Una línea del historial.</summary>
public sealed record Noted(string Event, string Path, long Size, bool IsRecopy, string? Reason, Guid Session, IReadOnlyDictionary<string, string> Device, IReadOnlyDictionary<string, string> Labels);

/// <summary>Cuánto hay de cada cosa en un diario, sumando sus destinos.</summary>
public sealed record Saved(int Delivered, int Pending, int Failed, int NoRoom, int Moves, bool Unfinished);

public enum Repeated { SkipAcrossDrops, CopyEveryPath, SkipAlways }

public enum Clash { Replace, KeepFirst }

/// <summary>Copiar o dejar el destino como el origen.</summary>
public enum SyncMode { Copy, Differences, Mirror, Sync }

/// <summary>Lo que haría una tirada en un destino (rutas relativas, en orden).</summary>
public sealed record Preview(string? Refused, IReadOnlyList<string> Scopes, IReadOnlyList<string> Delete, IReadOnlyList<string> Move, IReadOnlyList<string> Copy, long DeleteBytes);

/// <summary>Opciones de una tirada.</summary>
public sealed record CopySetup
{
    /// <summary>Null: lo que el motor hace por defecto (la carpeta tirada, sin lo de encima).</summary>
    public Layout? Layout { get; init; }

    /// <summary>El nombre de la carpeta con <see cref="Layout.CustomFolder"/>.</summary>
    public string? CustomFolder { get; init; }

    /// <summary>La carpeta del destino en la que se suelta (null: su raíz).</summary>
    public string? Within { get; init; }

    /// <summary>Clic derecho «solo ficheros»: aplana sea cual sea el modo (salvo la carpeta personalizada).</summary>
    public bool OnlyFiles { get; init; }

    /// <summary>Reintentos por fichero; null deja el valor por defecto del motor.</summary>
    public int? Retries { get; init; }

    /// <summary>Esperas antes de cada reintento; null deja las del motor.</summary>
    public IReadOnlyList<TimeSpan>? RetryDelays { get; init; }

    /// <summary>Dejar el destino como el origen (por defecto, solo copiar).</summary>
    public SyncMode Mode { get; init; }

    /// <summary>Omitir lo que ya está igual; null deja lo del motor.</summary>
    public bool? SkipIdentical { get; init; }

    /// <summary>El mismo fichero hacia otra ruta del destino.</summary>
    public Repeated Repeats { get; init; }

    /// <summary>Otro fichero hacia una ruta ya ocupada en la sesión.</summary>
    public Clash Conflicts { get; init; }

    /// <summary>Mover: quitar cada origen cuando todos sus destinos lo tengan.</summary>
    public bool Move { get; init; }

    /// <summary>Al mover, a la papelera.</summary>
    public bool Recycle { get; init; }

    /// <summary>Estructura distinta por destino (por su posición en la tirada).</summary>
    public IReadOnlyDictionary<int, (Layout Layout, string? Custom)>? PerTarget { get; init; }
}

/// <summary>El resultado de una tirada: cuántas transferencias acabaron de cada forma.</summary>
public sealed record Outcome(int Completed, int Skipped, int Failed, int Cancelled, int NoRoom = 0, int Removed = 0, int Kept = 0);

/// <summary>Una fila de la lista de trabajo vista desde fuera. <paramref name="Id"/> es el id del motor que la dio.</summary>
public sealed record WorkRow(object Id, string Path, string State, bool First);

/// <summary>Un evento visto desde fuera: qué pasó, con qué código y a qué fichero.</summary>
public sealed record Observed(string Kind, string? Code, string? Path, string? Text);

/// <summary>Un destino registrado en el motor bajo prueba.</summary>
public sealed record TargetRef(object Handle, string Root);

/// <summary>Lo que dio cambiar de disco de origen.</summary>
public sealed record Switching(bool Switched, int Files, string? From, string? To, IReadOnlyList<string> Missing);

/// <summary>Una tirada en curso.</summary>
public interface IJobUnderTest
{
    /// <summary>Cómo va ahora, también cuando ya terminó.</summary>
    public Task<JobShown> ProgressAsync();

    /// <summary>Termina siempre, con el recuento final.</summary>
    public Task<Outcome> Completion { get; }

    /// <summary>Los eventos de la tirada, desde su creación. Completos cuando <see cref="Completion"/> termina.</summary>
    public Task<IReadOnlyList<Observed>> EventsAsync();

    /// <summary>Añade rutas a la tirada. Si ya terminó, falla con <see cref="InvalidOperationException"/>.</summary>
    public Task AddAsync(IReadOnlyList<string> paths);

    /// <summary>Cancela lo que queda de la tirada.</summary>
    public void Cancel();
}

/// <summary>Un motor bajo prueba.</summary>
public interface IEngineUnderTest : IAsyncDisposable
{
    /// <summary>Registra un destino. Si su raíz no existe, falla con <see cref="DirectoryNotFoundException"/>.</summary>
    public Task<TargetRef> AddTargetAsync(string root, TargetSetup? setup = null);

    /// <summary>Las rutas, relativas al destino y en orden, que la sesión dejó en él.</summary>
    public Task<IReadOnlyList<string>> DeliveredAsync(TargetRef target);

    /// <summary>Quita de lo entregado esas rutas sin tocar el disco; contesta cuántas.</summary>
    public Task<int> ForgetDeliveredAsync(TargetRef target, IReadOnlyList<string> paths);

    /// <summary>Si un destino está conectado.</summary>
    public Task<bool> IsConnectedAsync(TargetRef target);

    /// <summary>La sesión de un destino (la que escribe en su marca).</summary>
    public Task<Guid> SessionAsync(TargetRef target);

    /// <summary>Reengancha a mano un destino desconectado en otra raíz.</summary>
    public Task ReconnectAsync(TargetRef target, string root);

    /// <summary>Empieza una sesión nueva; falla con <see cref="InvalidOperationException"/> si tiene trabajo abierto.</summary>
    public Task<Guid> ResetSessionAsync(TargetRef target);

    /// <summary>Los destinos registrados (sus handles), sin los retirados.</summary>
    public Task<IReadOnlyList<object>> TargetsAsync();

    public void SetAlias(TargetRef target, string? alias);

    public Task<string?> AliasAsync(TargetRef target);

    /// <summary>RAM de trozos compartidos en uso ahora mismo (leída y aún sin escribir).</summary>
    public long RamInUse { get; }

    /// <summary>Bytes de memoria nativa que el motor tiene pedidos al sistema.</summary>
    public long NativeLiveBytes { get; }

    /// <summary>Pausa un destino: en el acto o, con <paramref name="atNextFile"/>, al terminar lo que copia.</summary>
    public void Pause(TargetRef target, bool atNextFile = false);

    public void Resume(TargetRef target);

    /// <summary>Pausa general.</summary>
    public void PauseAll();

    public void ResumeAll();

    /// <summary>Si un destino se ve en pausa; sin destino, si hay pausa general.</summary>
    public Task<bool> IsPausedAsync(TargetRef? target = null);

    /// <summary>Cancela todo lo abierto de un destino.</summary>
    public void Cancel(TargetRef target);

    /// <summary>Tira rutas a unos destinos. Vuelve al momento.</summary>
    /// <summary>Las rutas completas de destino en el orden en que empezaron a copiarse, en todo el motor.</summary>
    public IReadOnlyList<string> Started { get; }

    /// <summary>Todos los eventos del motor vistos hasta ahora, en orden.</summary>
    public IReadOnlyList<Observed> Seen { get; }

    /// <summary>La lista de trabajo de un destino.</summary>
    public Task<IReadOnlyList<WorkRow>> WorkAsync(TargetRef target);

    /// <summary>Cuántos ficheros tiene la lista de un destino.</summary>
    public Task<int> WorkCountAsync(TargetRef target);

    /// <summary>Lo que dice un diario escrito por este motor (null: no hay, o está dañado).</summary>
    public Saved? ReadJournal(string path);

    /// <summary>Cómo se ve ahora un destino.</summary>
    public Task<Shown> ShowAsync(TargetRef target);

    /// <summary>Lo que el cliente anota de un destino en el historial.</summary>
    public void SetLabels(TargetRef target, IReadOnlyDictionary<string, string> labels);

    /// <summary>El historial de hoy de una carpeta.</summary>
    public IReadOnlyList<Noted> ReadHistory(string dir);

    /// <summary>Sigue la sesión de un diario escrito por este motor.</summary>
    public Task<IJobUnderTest> RestoreAsync(string path);

    /// <summary>Lo que haría una tirada en un destino, sin tocar nada.</summary>
    public Task<Preview> PreviewAsync(IReadOnlyList<string> paths, TargetRef target, CopySetup setup);

    /// <summary>Vuelve a copiar lo que falló hacia un destino.</summary>
    public Task RetryFailedAsync(TargetRef target);

    /// <summary>Da a otros destinos lo mismo que tiene uno.</summary>
    public Task<IJobUnderTest> CloneAsync(TargetRef from, IReadOnlyList<TargetRef> to, CopySetup? setup = null);

    /// <summary>Lo que no cupo en un destino, en orden.</summary>
    public Task<IReadOnlyList<WorkRow>> NoRoomAsync(TargetRef target);

    /// <summary>Vuelve a planificar lo que no cupo; null si no había nada.</summary>
    public Task<IJobUnderTest?> RequeueNoRoomAsync(TargetRef target, string? onlyPath = null);

    /// <summary>Vacía la lista de lo que no cupo. Contesta cuántos había.</summary>
    public Task<int> ClearNoRoomAsync(TargetRef target);

    /// <summary>Copia primero un fichero que espera.</summary>
    public Task<bool> CopyFirstAsync(TargetRef target, object id);

    /// <summary>Quita ficheros de la lista; contesta cuántos.</summary>
    public Task<int> RemoveFromWorkAsync(TargetRef target, IReadOnlyList<object> ids);

    /// <summary>Cancela un fichero de la lista; contesta si estaba vivo.</summary>
    public Task<bool> CancelFileAsync(TargetRef target, object id);

    /// <summary>Pausa o sigue la lectura de un disco de origen.</summary>
    public void PauseReader(string volume);

    public void ResumeReader(string volume);

    /// <summary>Cancela lo que falta por leer de un disco. Contesta cuánto.</summary>
    public Task<int> CancelReaderAsync(string volume);

    /// <summary>Cuántos ficheros se leen a la vez de un disco.</summary>
    public void SetParallel(string volume, int parallel);

    /// <summary>Otro disco ayuda. Contesta cuántos ficheros tiene y dónde; null si no puede ayudar.</summary>
    public Task<(int Files, string Folder)?> AddHelperAsync(string volume, string folder);

    /// <summary>Lo pendiente de un disco se lee de otro.</summary>
    public Task<Switching> SwitchAsync(string volume, string folder);

    /// <summary>Cambia la prioridad de un destino.</summary>
    public void SetPriority(TargetRef target, int priority);

    public IJobUnderTest Copy(IReadOnlyList<string> paths, IReadOnlyList<TargetRef> targets, CopySetup? setup = null);
}

/// <summary>Crea el motor de un escenario.</summary>
public static class Engines
{
    public static IEngineUnderTest Create(EngineSetup? setup = null) => new EngineUnderTest(setup ?? new EngineSetup());
}
