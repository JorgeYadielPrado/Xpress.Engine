using System.ComponentModel;
using System.Diagnostics;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>
/// Un intento de montar un disco: el nodo (<c>/dev/sdb1</c>), si se montó, si no respondió a tiempo
/// y, si falló, lo que dijo el sistema.
/// </summary>
public sealed record MountAttempt(string Device, bool Mounted, bool TimedOut, string? Detail);

/// <summary>
/// Linux: monta los discos USB y las tarjetas que están conectados pero sin montar, como hace el
/// gestor de archivos del escritorio (<c>udisksctl</c>, sin contraseña). Sin escritorio, o con
/// algunos, Linux no los monta solo y la app no los vería.
/// </summary>
/// <remarks>
/// Cada partición se intenta una sola vez por aparición: si el usuario la desmonta, no se vuelve a
/// montar hasta que el disco se desenchufe y se vuelva a enchufar. Las rutas del sistema y el
/// ejecutable se pueden cambiar para probarlo sin discos reales.
/// </remarks>
public sealed class LinuxAutoMount
{
    private static readonly TimeSpan MountTimeout = TimeSpan.FromSeconds(10);

    private readonly string _sys;
    private readonly string _mounts;
    private readonly string _byUuid;
    private readonly Func<string, (bool Ok, bool TimedOut, string Output)> _mount;
    private readonly Lock _sync = new();
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private bool _unavailable;

    /// <summary>El de este sistema: <c>/sys</c>, <c>/proc/self/mounts</c> y <c>udisksctl</c>.</summary>
    public LinuxAutoMount() : this("/sys", "/proc/self/mounts", "/dev/disk/by-uuid", Udisksctl) { }

    /// <summary>Con otras rutas y otra forma de montar (recibe <c>/dev/sdb1</c>): para probarlo.</summary>
    public LinuxAutoMount(string sys, string mounts, string byUuid, Func<string, (bool Ok, bool TimedOut, string Output)> mount)
    {
        _sys = sys;
        _mounts = mounts;
        _byUuid = byUuid;
        _mount = mount;
    }

    /// <summary>¿Falta <c>udisksctl</c>? Entonces no se intenta nada más.</summary>
    public bool Unavailable
    {
        get { lock (_sync) return _unavailable; }
    }

    /// <summary>
    /// Monta lo nuevo que esté sin montar y devuelve cada intento. Lo que ya estaba montado al verlo
    /// por primera vez cuenta como visto: si luego se desmonta, se deja así.
    /// </summary>
    public IReadOnlyList<MountAttempt> MountNew()
    {
        lock (_sync)
        {
            if (_unavailable) return [];
            var present = Partitions();
            _seen.IntersectWith(present);   // lo desenchufado se olvida: al volver, se monta otra vez
            var mounted = MountedSources();
            var attempts = new List<MountAttempt>();
            foreach (var node in present)
            {
                if (!_seen.Add(node) || mounted.Contains("/dev/" + node) || !HasFileSystem(node)) continue;
                (bool Ok, bool TimedOut, string Output) result;
                try { result = _mount("/dev/" + node); }
                catch (Win32Exception)
                {
                    // No está udisksctl: no hay con qué montar.
                    _unavailable = true;
                    return attempts;
                }
                attempts.Add(new MountAttempt("/dev/" + node, result.Ok, result.TimedOut, result.Ok || result.TimedOut ? null : result.Output.Trim()));
            }
            return attempts;
        }
    }

    // Particiones (o el disco entero, sin tabla) de los discos USB, extraíbles y tarjetas SD.
    private List<string> Partitions()
    {
        var nodes = new List<string>();
        var block = Path.Combine(_sys, "block");
        if (!Directory.Exists(block)) return nodes;
        try
        {
            foreach (var diskPath in Directory.EnumerateFileSystemEntries(block))
            {
                var disk = Path.GetFileName(diskPath);
                if (!IsPortable(disk, diskPath)) continue;
                var parts = Directory.EnumerateDirectories(diskPath)
                    .Where(p => Path.GetFileName(p).StartsWith(disk, StringComparison.Ordinal) && File.Exists(Path.Combine(p, "partition")))
                    .Select(Path.GetFileName)
                    .OfType<string>()
                    .ToList();
                nodes.AddRange(parts.Count > 0 ? parts : [disk]);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return nodes;
    }

    private static bool IsPortable(string disk, string diskPath)
    {
        if (disk.StartsWith("loop", StringComparison.Ordinal) || disk.StartsWith("ram", StringComparison.Ordinal)
            || disk.StartsWith("zram", StringComparison.Ordinal) || disk.StartsWith("dm-", StringComparison.Ordinal)
            || disk.StartsWith("md", StringComparison.Ordinal) || disk.StartsWith("sr", StringComparison.Ordinal))
            return false;
        if (disk.StartsWith("mmcblk", StringComparison.Ordinal)) return true;
        if (ReadText(Path.Combine(diskPath, "removable")) == "1") return true;
        try { return (new DirectoryInfo(diskPath).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? diskPath).Contains("/usb", StringComparison.Ordinal); }
        catch (IOException) { return false; }
    }

    // ¿Tiene sistema de ficheros? udev le da un enlace en /dev/disk/by-uuid.
    private bool HasFileSystem(string node)
    {
        try
        {
            return Directory.Exists(_byUuid) && Directory.EnumerateFileSystemEntries(_byUuid)
                .Any(link => new FileInfo(link).LinkTarget is { } target && Path.GetFileName(target) == node);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private HashSet<string> MountedSources()
    {
        var sources = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var line in File.ReadLines(_mounts))
                if (line.Split(' ') is { Length: > 1 } parts) sources.Add(parts[0]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return sources;
    }

    private static string? ReadText(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // udisksctl mount -b /dev/sdb1: monta en /media/<usuario>/<etiqueta> como el escritorio.
    private static (bool Ok, bool TimedOut, string Output) Udisksctl(string device)
    {
        var info = new ProcessStartInfo("udisksctl")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "mount", "-b", device, "--no-user-interaction" }) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = info };
        var error = new System.Text.StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (error) error.AppendLine(e.Data);
        };
        process.OutputDataReceived += (_, _) => { };   // se lee para que no se llene la tubería
        if (!process.Start()) throw new Win32Exception();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(MountTimeout))
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* ya terminó */ }
            return (false, true, "");
        }
        process.WaitForExit();   // vacía las lecturas pendientes
        lock (error) return (process.ExitCode == 0, false, error.ToString());
    }
}
