using Xpress.Engine.Host.Hosting;
using Xpress.Engine.Devices;
using Xpress.Engine.Devices.Platforms;

namespace Xpress.Engine.Host.Services;

/// <summary>
/// Activa como destino cada dispositivo visible que aparece, con el auto-enganche de
/// <c>Xpress.Engine.Devices</c> (<see cref="AutoAttachExtensions"/>). Aquí solo va lo de esta app: qué se activa y cómo (los ajustes)
/// y las notas del registro.
/// </summary>
internal sealed class AutoAttach : IAsyncDisposable
{
    private readonly CopyEngine _engine;
    private readonly Policy _policy;
    private readonly Action<DeviceAttacher<Device>> _notes;
    private AutoAttachment<Device>? _running;

    public AutoAttach(CopyEngine engine, EventFeed feed, Settings settings, DeviceScanner scanner, XpressEngineHostOptions options)
    {
        _engine = engine;
        // Linux: lo enchufado sin montar se monta antes de cada revisión (ajuste AutoMount).
        var mounter = OperatingSystem.IsLinux() ? new LinuxAutoMount() : null;
        Action? mountNew = mounter is null ? null : () =>
        {
            if (!settings.AutoMount || mounter.Unavailable) return;
            foreach (var attempt in mounter.MountNew())
                if (attempt.Mounted) feed.Note(HostTexts.Format("NoteMounted", attempt.Device), "acc");
                else if (attempt.TimedOut) feed.Note(HostTexts.Format("NoteMountTimedOut", attempt.Device), "warn");
                else feed.Note(HostTexts.Format("NoteMountFailed", attempt.Device, attempt.Detail ?? ""), "warn");
            if (mounter.Unavailable) feed.Note(HostTexts.Get("NoteMountUnavailable"), "warn");
        };
        _policy = new Policy(engine, settings, scanner, options, mountNew);
        if (DeviceProvider.Phones is { } phones)
            phones.ReadFailed += (device, e) => feed.Note(HostTexts.Format("NotePhoneReadFailed", device, e.Message), "warn");
        // Las notas del registro, suscritas antes de la primera revisión.
        _notes = attacher =>
        {
            attacher.ScanFailed += e => feed.Note(HostTexts.Format("NoteScanFailed", e.Message), "bad");
            attacher.Attached += (device, target) =>
                feed.Note(HostTexts.Format("NoteAttached", device.Name,
                    HostTexts.Get(target.Config.Read is IsolatedRead ? "ReadIsolated" : "ReadShared"),
                    HostTexts.Get(target.WriteMode == WriteMode.Unbuffered ? "WriteUnbuffered" : "WriteBuffered")), "acc");
            // Ocupado al leer su marca o un teléfono que se está desconectando: se reintenta solo, es un
            // aviso y no un fallo.
            attacher.AttachFailed += (device, e) => feed.Note(HostTexts.Format("NoteCannotBeTarget", device.Name, e.Message),
                DeviceAttacher<Device>.WillRetry(e) ? "warn" : "bad");
            attacher.FolderRestored += device => feed.Note(HostTexts.Format("NoteFolderRestored", device.Name), "warn");
            attacher.FolderRestoreFailed += (device, e) => feed.Note(HostTexts.Format("NoteFolderRestoreFailed", device.Name, e.Message), "bad");
            // Si la categoría o el override cambiaron mientras estaba desconectado, al volver se aplica
            // la profundidad que dicen los ajustes (antes se quedaba la de cuando se conectó).
            attacher.Scanned += devices =>
            {
                foreach (var device in devices) IndexDepths.Apply(engine, settings, device);
            };
        };
    }

    /// <summary>Empieza a enganchar (el mismo auto-enganche que cualquier app .NET, con la política de esta).</summary>
    public void Start(CancellationToken stopping) => _running = _engine.AutoAttach(_policy, _notes, stopping: stopping);

    /// <summary>Al cerrar el host: para la revisión y espera a que termine.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_running is { } running) await running.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Da de alta el dispositivo como destino desde su raíz, como el Copier: dónde queda cada cosa lo decide la estructura.</summary>
    public static Target Activate(CopyEngine engine, Settings settings, Device device, XpressEngineHostOptions? options = null)
    {
        var isolated = DeviceScanner.ReadsIsolated(device);
        var config = settings.ApplyCopy(new TargetConfig
        {
            Read = isolated ? Read.Isolated() : Read.Shared(),
            WriteMode = settings.WriteModeFor(device.Kind),
            IndexDepth = settings.IndexDepthFor(device.Id, device.Kind),
        });
        // Celulares y memorias leen y escriben por su cuenta: los pequeños nunca van por copia directa.
        if (isolated) config = config with { SmallFiles = SmallFileCopy.Shared };
        // Un disco de otro equipo o un celular se escriben con su driver: allí no hay «sin búfer».
        var driver = DriverFor(device, options);
        if (driver is not null) config = config with { WriteMode = WriteMode.Buffered };
        // El desarrollador puede ajustarla (lectura, escritura, RAM) antes de engancharlo.
        if (options?.TargetConfigurator is { } configure) config = configure(device, config);
        var target = driver is not null
            ? engine.AddTarget(driver, config, device.Identity)
            : engine.AddTarget(device.Root, config, device.Identity);
        // Nombre y tipo van con cada fichero al historial del día.
        target.Labels = new Dictionary<string, string> { ["name"] = device.Name, ["kind"] = device.Kind };
        target.Alias = settings.AliasFor(device.Id);
        if (target.Alias is { } alias) target.Labels = new Dictionary<string, string>(target.Labels) { ["alias"] = alias };
        return target;
    }

    /// <summary>¿Se puede activar ya? Una carpeta que existe, un disco de otro equipo que responde o un celular conectado.</summary>
    public static bool Available(Device device, XpressEngineHostOptions? options) =>
        options?.Remote?.Owns(device.Root) == true
        || DeviceProvider.Phones?.DriverFor(device.Root)?.RootExists() == true
        || (DevicePaths.IsFolder(device.Root) && Directory.Exists(device.Root));

    /// <summary>El driver de lo que no es una carpeta de este equipo: un disco de otro equipo o un celular (MTP).</summary>
    private static ITargetDriver? DriverFor(Device device, XpressEngineHostOptions? options) =>
        options?.Remote?.DriverFor(device.Root) ?? DeviceProvider.Phones?.DriverFor(device.Root);

    /// <summary>
    /// Los visibles se activan solos; el del equipo empieza oculto (suele ser el origen).
    /// </summary>
    private sealed class Policy(CopyEngine engine, Settings settings, DeviceScanner scanner, XpressEngineHostOptions options, Action? mountNew)
        : IAttachPolicy<Device>
    {
        public IReadOnlyList<Device> List()
        {
            mountNew?.Invoke();   // lo recién montado ya sale en esta misma revisión
            return scanner.List(engine.Targets, settings);
        }

        public string RootOf(Device device) => device.Root;

        // Una carpeta, un disco de otro equipo o un celular (con su driver MTP).
        public bool ShouldAttach(Device device) =>
            device.Visible && (DevicePaths.IsFolder(device.Root) || options.Remote?.Owns(device.Root) == true
                || DeviceProvider.Phones?.DriverFor(device.Root) is not null)
            && (options.AttachRule?.Invoke(device) ?? true);

        public Target Attach(Device device) => Activate(engine, settings, device, options);
    }
}
