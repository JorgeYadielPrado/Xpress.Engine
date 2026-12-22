using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>Destinos: añadirlos, normalizar su raíz y validar su configuración.</summary>
public sealed partial class CopyEngine
{
    /// <summary>
    /// Registra una carpeta como destino, con el driver de serie (<see cref="FileSystemTargetDriver"/>).
    /// Si es un dispositivo desconectado que vuelve (lo reconoce por su marca de sesión o, con más
    /// cautela, por su identidad y sus ficheros), devuelve <b>ese mismo</b> destino, ya reenganchado en
    /// la nueva ruta y con su sesión intacta. Si ya hay uno conectado en esa ruta, lo devuelve (la
    /// configuración debe coincidir o no indicarse).
    /// </summary>
    public Target AddTarget(string root, TargetConfig? config = null, DeviceIdentity? identity = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var full = NormalizeRoot(root);
        if (!Directory.Exists(full)) throw Texts.Error(m => new DirectoryNotFoundException(m), MessageCode.TargetNotFound, root);
        return AddTarget(new FileSystemTargetDriver(full), config, identity);
    }

    /// <summary>
    /// Registra un destino que se escribe con <paramref name="driver"/> (un teléfono, otro PC…). Las
    /// mismas reglas que con una carpeta: su raíz tiene que estar, nunca se crea, y si es un dispositivo
    /// desconectado que vuelve, se reengancha y desde entonces se escribe por este driver. Lo que la
    /// configuración pide y el driver no sabe hacer se rechaza aquí (<see cref="TargetDriverCapabilities"/>).
    /// </summary>
    public Target AddTarget(ITargetDriver driver, TargetConfig? config = null, DeviceIdentity? identity = null)
    {
        ArgumentNullException.ThrowIfNull(driver);
        ArgumentException.ThrowIfNullOrWhiteSpace(driver.Root);
        ArgumentNullException.ThrowIfNull(driver.Capabilities);
        var full = driver.Root;
        if (!driver.RootExists()) throw Texts.Error(m => new DirectoryNotFoundException(m), MessageCode.TargetNotFound, full);
        identity ??= DeviceIdentity.Empty;
        // Sin poder leer la marca no se sabe si es una sesión que vuelve: darlo de alta como nuevo la
        // perdería. Se rechaza y quien engancha lo intenta otra vez.
        if (!driver.TryReadMarker(out var marker)) throw EngineErrors.Reason(ReasonCode.MarkerUnreadable, full);
        // Una marca de una sesión que este engine no tiene solo vale un tiempo (SessionMarkerValidity).
        var markedUtc = marker is null ? null : driver.MarkerWrittenUtc();
        var markerValid = marker is not null && (markedUtc is not DateTime at || Clock.UtcNow - at <= Options.SessionMarkerValidity);

        var damaged = driver is FileSystemTargetDriver { HasDamagedMarker: true };
        var moved = marker is Guid session && HasMoved(session, full);

        Target? reattached = null;
        Target created;
        lock (Sync)
        {
            // 1. La marca de sesión manda: es ese dispositivo, con certeza (sea cual sea su edad).
            var owner = marker is Guid id ? _state.Targets.FirstOrDefault(t => t.SessionId == id) : null;
            // Figuraba en otra ruta y ya no está allí: volvió antes de que nadie notara que se fue.
            if (owner is { IsConnected: true } && moved && !Planner.PathComparer.Equals(owner.Root, full)) MarkDisconnected(owner);
            if (owner is { IsConnected: false })
            {
                Reattach(owner, driver, ReconnectHow.Marker);
                reattached = owner;
            }
            else if (owner is not null && Planner.PathComparer.Equals(owner.Root, full))
            {
                return owner;   // el mismo dispositivo, registrado otra vez
            }
            else
            {
                // 2. Ya hay un destino conectado en esa ruta: solo es él si el disco lo confirma. Si no, es
                //    otro dispositivo en la misma ruta (se cambió sin notar la desconexión): el de antes se
                //    da por desconectado y conserva su sesión.
                var existing = _state.Targets.FirstOrDefault(t => t.IsConnected && Planner.PathComparer.Equals(t.Root, full));
                if (existing is not null && owner is null)
                {
                    if (IsSameDevice(existing, marker, identity))
                    {
                        if (config is not null && config != existing.Config)
                            throw Texts.Error(m => new InvalidOperationException(m), MessageCode.TargetOtherConfig, full);
                        return existing;
                    }
                    MarkDisconnected(existing);
                }

                // 3. Sin marca en el disco: por identidad, solo con sesiones desconectadas que nunca
                //    tuvieron marca, todas las claves comunes iguales y algún fichero ya completado
                //    presente en la nueva ruta. Una sesión con marca solo se reconoce por ella.
                var candidates = marker is null && !identity.IsEmpty
                    ? _state.Targets.Where(t => !t.IsConnected && (damaged || !HadMarker(t)) && t.Identity.Matches(identity) && ReconnectMonitor.HasEvidence(t, driver)).ToList()
                    : [];
                if (candidates.Count == 1)
                {
                    Reattach(candidates[0], driver, ReconnectHow.Identity);
                    reattached = candidates[0];
                }
                else
                {
                    config ??= new TargetConfig();
                    Validate(config, driver.Capabilities);
                    // 4. Marca válida de una sesión que este engine no tiene (otro arranque): sigue con ella.
                    var adopt = markerValid && owner is null ? marker : null;
                    created = new Target(this, _state.NextTargetId(), driver, config, identity, adopt);
                    if (adopt is not null)
                    {
                        created.Marker.OnDisk = true;
                        created.Marker.Ever = true;
                    }
                    _state.Targets.Add(created);

                    if (adopt is Guid found) _hub.Publish(new SessionFound(created.Id, found, markedUtc));
                    if (candidates.Count > 1)
                        _hub.Publish(new ReconnectAmbiguous(created.Id, [.. candidates.Select(c => c.Id)]));
                    // Mismos datos que un dispositivo conectado (o una marca clonada): se acepta y se avisa.
                    var twin = owner ?? (identity.IsEmpty ? null
                        : _state.Targets.FirstOrDefault(t => t != created && t.IsConnected && t.Identity.Matches(identity)));
                    if (twin is not null) _hub.Publish(new DuplicateIdentity(created.Id, twin.Id));
                    return created;
                }
            }
        }
        AfterReattach(reattached!);
        return reattached!;
    }

    /// <summary>
    /// La sesión de esa marca figura conectada en otra ruta: si allí ya no está, es que el dispositivo cambió de sitio antes de
    /// que se notara. Si sigue, este es otro con la marca copiada. Si allí no deja leer, no se sabe: se rechaza y se reintenta.
    /// </summary>
    private bool HasMoved(Guid session, string full)
    {
        ITargetDriver? before;
        lock (Sync) before = _state.Targets.FirstOrDefault(t => t.IsConnected && t.SessionId == session && !Planner.PathComparer.Equals(t.Root, full))?.Driver;
        if (before is null) return false;
        if (!before.RootExists()) return true;
        if (!before.TryReadMarker(out var there)) throw EngineErrors.Reason(ReasonCode.MarkerUnreadable, before.Root);
        return there != session;
    }

    /// <summary>
    /// ¿El disco de esa ruta es el de <paramref name="existing"/>? Si le dejó su marca, solo si la marca
    /// sigue siendo la suya; si no la tiene, por identidad (sin identidad no hay con qué dudar).
    /// </summary>
    private static bool IsSameDevice(Target existing, Guid? marker, DeviceIdentity identity)
    {
        if (existing.Marker.OnDisk && !existing.Marker.Failed) return marker == existing.SessionId;
        if (marker is not null && existing.Marker.Ever) return marker == existing.SessionId;
        return identity.IsEmpty || existing.Identity.IsEmpty || existing.Identity.Matches(identity);
    }

    /// <summary>La sesión tuvo marca en su dispositivo: solo se la reconoce por ella.</summary>
    internal static bool HadMarker(Target t) => t.Config.SessionMarker && !t.Marker.Failed && t.Marker.Ever;

    private static string NormalizeRoot(string root)
    {
        var full = Path.GetFullPath(root);
        // La raíz de un volumen ("G:\", "\\?\Volume{...}\", "/") conserva su barra final.
        return Path.GetPathRoot(full) is { } volumeRoot && Planner.PathComparer.Equals(full, volumeRoot)
            ? full
            : Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>
    /// Que el modo de escritura de <paramref name="config"/> sea posible con su trozo y con lo que
    /// sabe hacer el driver.
    /// </summary>
    internal void ValidateWriteMode(TargetConfig config, TargetDriverCapabilities capabilities)
    {
        if (config.WriteMode != WriteMode.Unbuffered) return;
        if (!capabilities.Unbuffered)
            throw Texts.Error(m => new ArgumentException(m), MessageCode.DriverNoUnbuffered);
        // Sin caché, cada escritura empieza en un múltiplo del trozo: el trozo tiene que estar alineado.
        var chunk = config.Read is IsolatedRead own ? own.Chunk : Options.SharedChunk;
        if (chunk % Internal.Unbuffered.Alignment != 0)
            throw Texts.Error(m => new ArgumentException(m), MessageCode.UnbufferedChunkAlignment, chunk, Internal.Unbuffered.Alignment);
    }

    private void Validate(TargetConfig config, TargetDriverCapabilities capabilities)
    {
        // Lo que el engine siempre necesita del driver: escribir a trozos en un parcial y renombrarlo.
        if (!capabilities.WritesInChunks)
            throw Texts.Error(m => new ArgumentException(m), MessageCode.DriverNoChunks);
        if (!capabilities.Renames)
            throw Texts.Error(m => new ArgumentException(m), MessageCode.DriverCannotRename);
        ValidateWriteMode(config, capabilities);
        if (config.Validate() is { } invalid) throw Texts.Error(m => new ArgumentException(m), invalid);
    }
}
