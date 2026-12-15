namespace Xpress.Engine.Host.Services;

// Carpetas de red registradas por el usuario (\\servidor\recurso o un recurso ya montado).
internal sealed partial class Settings
{
    public List<string> NetworkShares { get; set; } = [];

    /// <summary>Las carpetas de red registradas (copia: se puede leer desde otro hilo).</summary>
    public IReadOnlyList<string> NetworkShareList()
    {
        lock (_sync) return [.. NetworkShares];
    }

    /// <summary>Registra una carpeta de red. Devuelve el error (texto y código fijo) o null si todo fue bien.</summary>
    public HostError? AddNetworkShare(string? path)
    {
        var clean = path?.Trim() ?? "";
        if (clean.Length == 0) return HostTexts.Error("ShareNeedPath");
        if (clean.Contains("://", StringComparison.Ordinal))
            return OperatingSystem.IsWindows()
                ? HostTexts.Error("ShareWindowsFormat")
                : HostTexts.Error("ShareMountFirst");
        if (!Path.IsPathFullyQualified(clean)) return HostTexts.Error("ShareNeedFullPath");
        clean = Path.TrimEndingDirectorySeparator(clean);
        // Al arrastrar puede llegar un fichero: solo valen carpetas.
        if (File.Exists(clean)) return HostTexts.Error("ShareIsFile");
        lock (_sync)
        {
            if (NetworkShares.Contains(clean, StringComparer.OrdinalIgnoreCase)) return HostTexts.Error("ShareAlreadyRegistered");
            NetworkShares.Add(clean);
            Save();
        }
        return null;
    }

    /// <summary>Quita una carpeta de red registrada. False si no estaba.</summary>
    public bool RemoveNetworkShare(string? path)
    {
        var clean = Path.TrimEndingDirectorySeparator(path?.Trim() ?? "");
        lock (_sync)
        {
            if (NetworkShares.RemoveAll(s => string.Equals(s, clean, StringComparison.OrdinalIgnoreCase)) == 0) return false;
            Save();
            return true;
        }
    }
}
