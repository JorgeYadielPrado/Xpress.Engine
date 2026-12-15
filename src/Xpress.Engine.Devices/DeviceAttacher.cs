using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// Lo que decide la app al enganchar dispositivos: cuáles hay, cuáles se activan solos y con qué
/// configuración. <typeparamref name="TDevice"/> es el dispositivo tal como lo ve la app
/// (<see cref="DeviceInfo"/> o el suyo propio, con nombre, tipo elegido a mano, visibilidad…).
/// </summary>
public interface IAttachPolicy<TDevice>
{
    /// <summary>Los dispositivos montados ahora.</summary>
    IReadOnlyList<TDevice> List();

    /// <summary>La raíz montada del dispositivo.</summary>
    string RootOf(TDevice device);

    /// <summary>¿Se activa solo como destino al aparecer?</summary>
    bool ShouldAttach(TDevice device);

    /// <summary>Lo da de alta como destino (<see cref="ICopyEngine.AddTarget(string, TargetConfig?, DeviceIdentity?)"/>) con su configuración.</summary>
    Target Attach(TDevice device);
}

/// <summary>
/// Activa como destino cada dispositivo que aparece, sin que el operador toque nada. Si vuelve uno
/// que se desconectó, registrarlo otra vez deja que el engine lo reenganche a su sesión (marca o
/// identidad). No sabe de ajustes ni de textos: lo que pasa lo cuenta con eventos.
/// </summary>
/// <remarks>
/// Los eventos se lanzan desde el hilo que revisa, sin ningún candado cogido. Una excepción en un
/// manejador corta esa revisión y sale por <see cref="ScanFailed"/>; la siguiente revisión sigue.
/// Lo mismo se puede leer con <c>await foreach</c> (<see cref="ReadEventsAsync"/>).
/// </remarks>
public sealed class DeviceAttacher<TDevice>(ICopyEngine engine, IAttachPolicy<TDevice> policy)
{
    /// <summary>Cada cuánto se revisa por defecto.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(1.5);

    private readonly HashSet<string> _failed = new(StringComparer.OrdinalIgnoreCase);
    // Los que no dejaron leer su marca: se reintentan en cada revisión y se avisa solo la primera vez.
    private readonly HashSet<string> _retrying = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _present = new(StringComparer.OrdinalIgnoreCase);
    // Destinos cuya carpeta no se pudo recrear: se avisa una vez, no en cada revisión.
    private readonly HashSet<Guid> _restoreFailed = [];

    /// <summary>Se activó como destino.</summary>
    public event Action<TDevice, Target>? Attached;

    /// <summary>No se pudo activar (E/S o permisos). No se reintenta hasta que se quite y se vuelva a poner.</summary>
    public event Action<TDevice, Exception>? AttachFailed;

    /// <summary>Su carpeta de trabajo se había borrado con el dispositivo montado y se creó otra vez.</summary>
    public event Action<TDevice>? FolderRestored;

    /// <summary>No se pudo recrear su carpeta de trabajo. Una vez por destino hasta que se recree o desaparezca.</summary>
    public event Action<TDevice, Exception>? FolderRestoreFailed;

    /// <summary>Una revisión falló entera (la siguiente se hace igual).</summary>
    public event Action<Exception>? ScanFailed;

    /// <summary>Terminó una revisión, con los dispositivos que había.</summary>
    public event Action<IReadOnlyList<TDevice>>? Scanned;

    // Quienes leen los avisos con ReadEventsAsync. Hoja: dentro no se coge ningún otro candado.
    private readonly Lock _sync = new();
    private readonly List<Channel<AttachEvent<TDevice>>> _readers = [];
    private bool _stopped;

    /// <summary>Cuántos avisos guarda cada lector si no los va leyendo; pasado eso, se pierden los más viejos.</summary>
    public const int EventCapacity = 1_000;

    /// <summary>
    /// Los avisos del enganche desde ahora, para leerlos con <c>await foreach</c>: los mismos que sus
    /// eventos (<see cref="DeviceAttached{TDevice}"/>, <see cref="DeviceAttachFailed{TDevice}"/>…). Termina
    /// cuando para la revisión (<see cref="Start"/>) o al cancelar <paramref name="cancellationToken"/>. Si
    /// no se leen, se guardan los últimos <see cref="EventCapacity"/>.
    /// </summary>
    /// <param name="cancellationToken">Para dejar de leer.</param>
    public IAsyncEnumerable<AttachEvent<TDevice>> ReadEventsAsync(CancellationToken cancellationToken = default)
    {
        // Se apunta ya (no al empezar a recorrerlo): no se pierde lo que pase entre medias.
        var channel = Channel.CreateBounded<AttachEvent<TDevice>>(
            new BoundedChannelOptions(EventCapacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        lock (_sync)
        {
            if (_stopped) channel.Writer.TryComplete();
            else _readers.Add(channel);
        }
        return ReadAsync(channel, cancellationToken);
    }

    private async IAsyncEnumerable<AttachEvent<TDevice>> ReadAsync(Channel<AttachEvent<TDevice>> channel,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var e in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return e;
        }
        finally
        {
            lock (_sync) _readers.Remove(channel);
        }
    }

    private void Publish(AttachEvent<TDevice> e)
    {
        lock (_sync)
            foreach (var reader in _readers) reader.Writer.TryWrite(e);
    }

    /// <summary>Revisa cada <paramref name="interval"/> (por defecto <see cref="DefaultInterval"/>) hasta que se pare.</summary>
    public async Task Start(CancellationToken stopping, TimeSpan? interval = null)
    {
        try
        {
            await LoopAsync(stopping, interval).ConfigureAwait(false);
        }
        finally
        {
            // Quien lee los avisos termina con la revisión.
            List<Channel<AttachEvent<TDevice>>> readers;
            lock (_sync)
            {
                _stopped = true;
                readers = [.. _readers];
            }
            foreach (var reader in readers) reader.Writer.TryComplete();
        }
    }

    private async Task LoopAsync(CancellationToken stopping, TimeSpan? interval)
    {
        // Revisar puede tardar (el sistema tarda en listar): nunca en el hilo de quien llama, que
        // puede ser el de una ventana.
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        var every = interval ?? DefaultInterval;
        while (!stopping.IsCancellationRequested)
        {
            try { Scan(); }
            catch (Exception e) { Publish(new DeviceScanFailed<TDevice>(e)); ScanFailed?.Invoke(e); }
            try { await Task.Delay(every, stopping).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Una revisión. No se llama a la vez que <see cref="Start"/>: el bucle ya la hace.</summary>
    public void Scan()
    {
        var devices = policy.List();
        var roots = devices.Select(policy.RootOf).ToList();
        _failed.IntersectWith(roots); // si lo quitan y vuelven a poner, se reintenta
        _retrying.IntersectWith(roots);
        var previous = _present;
        _present = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
        _restoreFailed.IntersectWith(engine.Targets.Select(t => t.SessionId));
        foreach (var device in devices.Where(d => previous.Contains(policy.RootOf(d))))
            RestoreFolders(device);
        foreach (var device in devices)
        {
            // Si ya tiene un destino conectado, nada; si el que tiene está desconectado (se quitó sin
            // trabajo, así que ya no lleva marca), registrarlo otra vez lo reengancha por identidad.
            var root = policy.RootOf(device);
            if (!policy.ShouldAttach(device) || _failed.Contains(root)
                || DevicePaths.TargetsIn(engine.Targets, root).Any(t => t.IsConnected)) continue;
            Target target;
            try
            {
                target = policy.Attach(device);
            }
            catch (IOException e) when (WillRetry(e))
            {
                // Está, pero ocupado: no se sabe si trae una sesión. Darlo de alta ahora como nuevo la
                // perdería; se espera a la próxima revisión. O es un teléfono que el sistema aún lista
                // pero ya no atiende (se está desconectando): tampoco es un fallo definitivo.
                if (_retrying.Add(root)) { Publish(new DeviceAttachFailed<TDevice>(device, e, WillRetry: true)); AttachFailed?.Invoke(device, e); }
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                _failed.Add(root);
                Publish(new DeviceAttachFailed<TDevice>(device, e, WillRetry: false));
                AttachFailed?.Invoke(device, e);
                continue;
            }
            _retrying.Remove(root);
            Publish(new DeviceAttached<TDevice>(device, target));
            Attached?.Invoke(device, target);
        }
        Publish(new DeviceScanFinished<TDevice>(devices));
        Scanned?.Invoke(devices);
    }

    /// <summary>
    /// ¿Ese fallo al activar se vuelve a intentar en la siguiente revisión? Sí si el dispositivo no dejó
    /// leer su marca (<see cref="ReasonCode.MarkerUnreadable"/>) o si es un destino que no es carpeta
    /// (un teléfono) que ya no está: el sistema lo lista un momento más mientras se desconecta o
    /// reconecta. Lo demás (permisos, un disco que no se puede usar) espera a que se quite y se ponga.
    /// </summary>
    public static bool WillRetry(Exception e) =>
        EngineErrors.ReasonOf(e) == ReasonCode.MarkerUnreadable
        || EngineErrors.MessageOf(e) == MessageCode.TargetNotFound && EngineErrors.ArgsOf(e) is [string root, ..] && !DevicePaths.IsFolder(root);

    /// <summary>
    /// Alguien borró la carpeta de trabajo con el dispositivo enchufado (sigue montado desde la
    /// revisión anterior, así que es el mismo). El engine no puede saberlo, el cliente sí: se
    /// vuelve a crear la carpeta y, si el engine lo dio por desconectado, se reengancha.
    /// Si el dispositivo se desenchufó de verdad, no se toca: eso lo decide el engine con su marca.
    /// </summary>
    private void RestoreFolders(TDevice device)
    {
        var root = policy.RootOf(device);
        foreach (var target in DevicePaths.TargetsIn(engine.Targets, root))
        {
            // Un celular (MTP) no es una carpeta de este equipo: su raíz (mtp://…) no se puede crear
            // con Directory, y de su carpeta de trabajo se ocupa su driver.
            if (!target.Driver.Capabilities.FileSystem || !DevicePaths.IsValidFolder(target.Root)) continue;
            if (Directory.Exists(target.Root)) { _restoreFailed.Remove(target.SessionId); continue; }
            try
            {
                if (!Directory.Exists(root)) return; // se acaba de desenchufar
                Directory.CreateDirectory(target.Root);
                if (!target.IsConnected) target.Reconnect();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // Se sigue intentando en cada revisión, pero se avisa una sola vez.
                if (_restoreFailed.Add(target.SessionId))
                {
                    Publish(new DeviceFolderRestoreFailed<TDevice>(device, e));
                    FolderRestoreFailed?.Invoke(device, e);
                }
                continue;
            }
            _restoreFailed.Remove(target.SessionId);
            Publish(new DeviceFolderRestored<TDevice>(device));
            FolderRestored?.Invoke(device);
        }
    }
}

/// <summary>
/// La política más simple, para apps que no tienen la suya: engancha todo lo que no es el disco del
/// sistema ni lo que no es una carpeta (un teléfono por MTP, hasta que haya driver); memorias y teléfonos leen aislados, los discos comparten lector. Por tipo, nunca por tamaño.
/// </summary>
public sealed class DefaultAttachPolicy(ICopyEngine engine, IDeviceProvider provider) : IAttachPolicy<DeviceInfo>
{
    /// <inheritdoc/>
    public IReadOnlyList<DeviceInfo> List() => provider.List();

    /// <inheritdoc/>
    public string RootOf(DeviceInfo device) => device.Root;

    /// <inheritdoc/>
    public bool ShouldAttach(DeviceInfo device) => !device.IsSystem && DevicePaths.IsFolder(device.Root);

    /// <inheritdoc/>
    public Target Attach(DeviceInfo device)
    {
        var config = new TargetConfig
        {
            Read = device.Kind is DeviceKind.Memory or DeviceKind.Phone ? Read.Isolated() : Read.Shared(),
        };
        var target = engine.AddTarget(device.Root, config, device.Identity);
        target.Labels = new Dictionary<string, string> { ["name"] = device.Label ?? device.Root };
        return target;
    }
}
