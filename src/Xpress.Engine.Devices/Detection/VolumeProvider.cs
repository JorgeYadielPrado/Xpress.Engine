using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// Base de los proveedores de discos. A cada volumen se le pregunta por su lado y con plazo: uno colgado (una unidad de red caída, un disco que
/// falla) nunca frena la lista ni a los demás. Lo que no cambia mientras está montado (tipo, bus, etiqueta, identidad) se mira una vez por montaje;
/// el espacio libre, en cada lista.
/// </summary>
internal abstract class VolumeProvider : IDeviceProvider
{
    /// <summary>El id de uno que no dice cuál es: se le da uno mientras siga montado.</summary>
    protected const string NoId = "";

    private readonly Lock _sync = new();
    private readonly Dictionary<string, Volume> _volumes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Lo que espera la lista a que contesten. Lo que tarde más sale en una de las siguientes.</summary>
    public TimeSpan AnswerLimit { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Cuándo se vuelve a mirar qué es un volumen que no se dejó mirar.</summary>
    public TimeSpan RetryAfter { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Un volumen montado: lo último que contestó y si se le está preguntando.</summary>
    private sealed class Volume
    {
        public Task Reading = Task.CompletedTask;
        public bool IsLate;            // ya se le esperó una vez y no contestó: no se le vuelve a esperar
        public bool? IsForFiles;       // si es de guardar ficheros; null, no se ha mirado
        public DeviceInfo? Known;      // lo que sale en la lista; null, no está listo
        public DeviceInfo? Described;  // lo que no cambia mientras está montado
        public uint Serial;            // el del que se describió
        public long RetryAt;           // si no se dejó mirar, desde cuándo se prueba otra vez
    }

    public IReadOnlyList<DeviceInfo> List()
    {
        List<string> roots = [.. Mounted().Distinct(StringComparer.OrdinalIgnoreCase)];
        List<Volume> asked = [];
        lock (_sync)
        {
            foreach (var gone in _volumes.Keys.Except(roots, StringComparer.OrdinalIgnoreCase).ToList())
            {
                _volumes.Remove(gone);
            }

            foreach (var root in roots)
            {
                if (!_volumes.TryGetValue(root, out var volume))
                {
                    _volumes[root] = volume = new Volume();
                }

                if (volume.Reading.IsCompleted)
                {
                    volume.IsLate = false;
                    volume.Reading = Task.Run(() => Ask(root, volume));
                }
                if (!volume.IsLate)
                {
                    asked.Add(volume);
                }
            }
        }
        if (!Task.WaitAll([.. asked.Select(v => v.Reading)], AnswerLimit))
        {
            lock (_sync)
            {
                foreach (var volume in asked.Where(v => !v.Reading.IsCompleted))
                {
                    volume.IsLate = true;
                }
            }
        }
        // De uno que no contesta vale lo último: sigue enchufado. Si nunca contestó, no sale.
        lock (_sync)
        {
            return [.. roots.Select(r => _volumes.GetValueOrDefault(r)?.Known).OfType<DeviceInfo>()];
        }
    }

    /// <summary>Nunca lanza.</summary>
    private void Ask(string root, Volume volume)
    {
        DeviceInfo? known = null;
        try
        {
            known = Read(root, volume);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { known = null; }   // no está listo, o se acaba de ir
        if (known is null)
        {
            volume.Described = null;   // un lector vacío: lo que pongan luego puede ser otro, aunque mida lo mismo
        }

        lock (_sync)
        {
            volume.Known = known;
        }
    }

    private DeviceInfo? Read(string root, Volume volume)
    {
        if (!(volume.IsForFiles ??= IsForFiles(root)))
        {
            return null;
        }

        if (Measure(root) is not { } size || size.Total <= 0)
        {
            return null;
        }

        var (total, free, format, serial) = size;
        // Si cambió de tamaño o de número de serie, es otro en el mismo sitio.
        if (volume.Described is null || volume.Described.TotalBytes != total || volume.Serial != serial || volume.RetryAt != 0 && Environment.TickCount64 >= volume.RetryAt)
        {
            var described = TryDescribe(root, format, total);
            volume.RetryAt = described is null ? Environment.TickCount64 + (long)RetryAfter.TotalMilliseconds : 0;
            volume.Serial = serial;
            volume.Described = described ?? new DeviceInfo(NoId, root, null, DeviceKind.External, DeviceBus.Unknown, false, false, format, total, free, null, DeviceIdentity.Empty);
            if (volume.Described.Id == NoId)
            {
                volume.Described = volume.Described with { Id = Guid.NewGuid().ToString() };
            }
        }
        return volume.Described with { FreeBytes = free, FileSystem = VolumeRules.FileSystemName(volume.Described.FileSystem) };
    }

    /// <summary>Lo que mide y lo que le queda. Null si no está listo.</summary>
    protected virtual VolumeSize? Measure(string root) => VolumeSize.Of(root);

    private DeviceInfo? TryDescribe(string root, string format, long total)
    {
        try
        {
            return Describe(root, format, total);
        }
        catch (Exception) { return null; }   // no se deja mirar: sale sin saber qué es y se prueba otra vez luego
    }

    /// <summary>Las raíces montadas que interesan. Sin tocar los discos: uno colgado no puede frenar esto.</summary>
    protected abstract IEnumerable<string> Mounted();

    /// <summary>Si es para guardar ficheros. Uno del propio sistema (arranque, recuperación) no sale. Se mira una vez por montaje.</summary>
    protected virtual bool IsForFiles(string root) => true;

    /// <summary>Tipo, bus, etiqueta e identidad de un volumen. Null si ahora no se pudo saber.</summary>
    protected abstract DeviceInfo? Describe(string root, string format, long total);

    /// <summary>Un recurso de red ya montado: se reconoce por de dónde viene, aunque vuelva montado en otra ruta.</summary>
    protected static DeviceInfo Share(string root, string format, long total, string? source) =>
        new(source is null ? NoId : $"share:{ShareAddress.KeyOf(source)}", root, Path.GetFileName(root), DeviceKind.Network, DeviceBus.Network, false, false, format, total, 0, null, ShareAddress.IdentityOf(source));
}
