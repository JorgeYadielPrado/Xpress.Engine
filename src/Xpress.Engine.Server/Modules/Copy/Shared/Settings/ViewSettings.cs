using Xpress.Engine.Explorer;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Settings;

/// <summary>Cómo se mira un tipo de dispositivo.</summary>
internal abstract record ViewSettings
{
    /// <summary>Cuánto se lee por adelantado.</summary>
    public Ahead Ahead { get; init; } = Ahead.Root;

    /// <summary>Mirar sale de lo que ya se sabe, sin tocar el dispositivo.</summary>
    public bool FromMemory { get; init; }

    /// <summary>Carpetas que no se leen por adelantado, ni lo de dentro, desde la raíz del dispositivo.</summary>
    public IReadOnlyList<string> Skip { get; init; } = [];

    /// <summary>Además no se enseñan, si no se pide.</summary>
    public bool HideSkipped { get; init; } = true;

    public DiskView ToView() => new() { Ahead = Ahead, FromMemory = FromMemory, Skip = Skip, HideSkipped = HideSkipped };

    /// <summary>La lista con esas carpetas, o sin ellas. No se añade la que ya está dentro de otra.</summary>
    public IReadOnlyList<string> SkipWith(IReadOnlyList<string> folders, bool skip)
    {
        var all = Skip.ToList();
        foreach (var folder in folders)
        {
            if (!skip)
            {
                all.RemoveAll(f => Clean(f).Equals(folder, StringComparison.OrdinalIgnoreCase));
            }
            else if (!all.Exists(f => $"{folder}/".StartsWith($"{Clean(f)}/", StringComparison.OrdinalIgnoreCase)))
            {
                all.Add(folder);
            }
        }

        return all;
    }

    private static string Clean(string folder) => folder.Replace('\\', '/').Trim('/');
}

/// <summary>Un disco. De serie se saltan las carpetas del sistema de este equipo.</summary>
internal sealed record DiskViewSettings : ViewSettings
{
    public DiskViewSettings() => Skip = OperatingSystem.IsWindows()
        ? ["Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information", "Recovery", "PerfLogs", "$WinREAgent", "AppData"]
        : OperatingSystem.IsMacOS()
        ? ["System", "Library", "Applications", "private", "usr", "bin", "sbin", "cores", "opt", "Volumes", ".Spotlight-V100", ".fseventsd", ".Trashes"]
        : ["proc", "sys", "dev", "run", "usr", "bin", "sbin", "lib", "lib64", "boot", "etc", "var", "snap", "tmp", "lost+found", ".cache", ".local"];
}

/// <summary>Una memoria o una tarjeta. De serie se saltan las carpetas que crean los sistemas en ellas.</summary>
internal sealed record MemoryViewSettings : ViewSettings
{
    public MemoryViewSettings() => Skip = ["System Volume Information", "$RECYCLE.BIN", ".Trashes", ".Spotlight-V100", ".fseventsd", "LOST.DIR", "lost+found"];
}

/// <summary>Un celular. De serie se mira de memoria, porque hace una sola cosa a la vez, y se saltan las carpetas que trae.</summary>
internal sealed record PhoneViewSettings : ViewSettings
{
    public PhoneViewSettings() => (FromMemory, Skip) = (true,
    [
        "Android", "Alarms", "Audiobooks", "DCIM", "Documents", "Download", "Movies", "Music", "Notifications", "Pictures", "Podcasts", "Recordings", "Ringtones",
        "WhatsApp", "Telegram", "MIUI", "bluetooth",
    ]);
}
