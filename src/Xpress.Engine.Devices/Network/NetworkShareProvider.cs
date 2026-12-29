using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// Carpetas de red que registra el usuario (<c>\\servidor\recurso</c>, un recurso ya montado o
/// cualquier carpeta) como dispositivos de tipo <see cref="DeviceKind.Network"/>.
/// <para>
/// Cada carpeta se sondea en segundo plano, todas a la vez y con tiempo límite: un servidor que no
/// responde nunca frena la lista ni a las demás. Una carpeta que responde se revisa cada
/// <see cref="Interval"/>; una que no, cada <see cref="RetryInterval"/>. Mientras no responde no
/// sale en la lista: para quien la use como destino, está desconectada.
/// </para>
/// Se suma a los del sistema con <see cref="DeviceProvider.Combine"/>.
/// </summary>
internal sealed class NetworkShareProvider : IDeviceProvider
{
    private readonly Func<IReadOnlyList<string>> _shares;
    private readonly Lock _sync = new();
    private readonly Dictionary<string, Probe> _probes = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="shares">Las carpetas registradas; se leen en cada lista, así que pueden cambiar.</param>
    public NetworkShareProvider(Func<IReadOnlyList<string>> shares) => _shares = shares;

    /// <summary>Con una lista fija de carpetas.</summary>
    public NetworkShareProvider(params string[] shares) : this(() => shares) { }

    /// <summary>Con qué se miden las esperas. Por defecto, el del equipo.</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Cada cuánto se revisa una carpeta que responde. Por defecto, 5 s.</summary>
    public TimeSpan Interval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Cada cuánto se vuelve a probar una carpeta que no responde. Por defecto, 10 s.</summary>
    public TimeSpan RetryInterval { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Lo que puede tardar una revisión. Si se pasa, la carpeta cuenta como que no responde hasta
    /// que la revisión acabe. Por defecto, 5 s.
    /// </summary>
    public TimeSpan ProbeTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// El idioma de los textos de <see cref="Status"/> (como «no responde»). Null: el de la interfaz
    /// del hilo (<see cref="System.Globalization.CultureInfo.CurrentUICulture"/>). Se puede cambiar
    /// en caliente.
    /// </summary>
    public System.Globalization.CultureInfo? Culture { get; set; }

    /// <summary>Cómo está cada carpeta registrada, para enseñarlo en la interfaz.</summary>
    public IReadOnlyList<NetworkShareStatus> Status()
    {
        var shares = Normalized();
        var culture = Culture;
        lock (_sync)
        {
            return shares.Select(path => _probes.TryGetValue(path, out var p)
                ? new NetworkShareStatus(path, p.Info is not null, p.CheckedUtc,
                    p.NotResponding ? p.Error ?? DeviceTexts.Get("ShareNotResponding", culture) : null)
                : new NetworkShareStatus(path, false, null, null)).ToList();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<DeviceInfo> List()
    {
        var shares = Normalized();
        var now = Time.Steady();
        lock (_sync)
        {
            foreach (var gone in _probes.Keys.Where(k => !shares.Contains(k)).ToList())
            {
                _probes.Remove(gone);
            }

            foreach (var path in shares)
            {
                if (!_probes.TryGetValue(path, out var probe))
                {
                    _probes[path] = probe = new Probe();
                }

                if (probe.Running)
                {
                    // Un servidor colgado puede tardar minutos en devolver el error: no responde.
                    if (now - probe.Started > ProbeTimeout)
                    {
                        probe.Info = null;
                        probe.Error = null;
                        probe.NotResponding = true;
                    }
                    continue;
                }
                if (now < probe.Next)
                {
                    continue;
                }

                probe.Running = true;
                probe.Started = now;
                // Sin esperarla: la lista nunca se frena por un servidor. Lo que responda sale en la
                // siguiente. Check nunca lanza: todo fallo queda anotado en la carpeta.
                _ = Task.Run(() => Check(path, probe));
            }
            return shares.Select(path => _probes.TryGetValue(path, out var p) ? p.Info : null).OfType<DeviceInfo>().ToList();
        }
    }

    private void Check(string path, Probe probe)
    {
        DeviceInfo? info = null;
        string? error = null;
        try
        {
            info = Describe(path);
        }
        catch (Exception e)   // cualquier fallo al mirar la carpeta es «no responde», con su motivo
        {
            error = e.Message;
        }
        lock (_sync)
        {
            probe.Info = info;
            // Sin motivo del sistema, «no responde» se traduce al pedir el estado.
            probe.Error = info is null ? error : null;
            probe.NotResponding = info is null;
            probe.CheckedUtc = DateTime.UtcNow;
            probe.Next = Time.Steady() + (info is null ? RetryInterval : Interval);
            probe.Running = false;
        }
    }

    /// <summary>La carpeta como dispositivo, o null si no está (el engine nunca crea la raíz de un destino).</summary>
    private static DeviceInfo? Describe(string path)
    {
        if (!Directory.Exists(path))
        {
            return null;
        }

        var (total, free, format, _) = VolumeSize.Of(path) ?? new(0, 0, "");
        format = VolumeRules.FileSystemName(format);
        var key = ShareAddress.KeyOf(path);
        return new DeviceInfo($"share:{key}", path, Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
            DeviceKind.Network, DeviceBus.Network, false, false, format, total, free, null, ShareAddress.IdentityOf(path));
    }

    private HashSet<string> Normalized()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in _shares())
        {
            if (!string.IsNullOrWhiteSpace(raw))
            {
                result.Add(Path.TrimEndingDirectorySeparator(raw.Trim()));
            }
        }

        return result;
    }

    private sealed class Probe
    {
        public bool Running;
        public DateTimeOffset Started;
        public DeviceInfo? Info;
        public string? Error;
        public bool NotResponding;
        public DateTime? CheckedUtc;
        public DateTimeOffset Next;
    }
}
