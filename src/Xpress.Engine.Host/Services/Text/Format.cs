namespace Xpress.Engine.Host.Services;

/// <summary>Textos en español para el registro y los resúmenes.</summary>
internal static class Format
{
    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.#} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.#} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} B",
    };

    /// <summary>Lo tirado: el nombre si es uno, o cuántos elementos.</summary>
    public static string Describe(IReadOnlyList<string> paths) =>
        paths.Count == 1 ? Path.GetFileName(Path.TrimEndingDirectorySeparator(paths[0])) : HostTexts.Plural("CountItems", paths.Count);

    public static string KindText(string kind) => kind switch
    {
        "boot" => HostTexts.Get("KindBoot"),
        "hdd" => HostTexts.Get("KindHdd"),
        "external" => HostTexts.Get("KindExternal"),
        "network" => HostTexts.Get("KindNetwork"),
        "memory" => HostTexts.Get("KindMemory"),
        "cell" => HostTexts.Get("KindCell"),
        _ => kind,
    };

    public static string StateText(string state) => state switch
    {
        "copy" => HostTexts.Get("StateCopy"),
        "queued" => HostTexts.Get("StateQueued"),
        "paused" => HostTexts.Get("StatePaused"),
        "off" => HostTexts.Get("StateOff"),
        "done" => HostTexts.Get("StateDone"),
        "errors" => HostTexts.Get("StateErrors"),
        "cancelled" => HostTexts.Get("StateCancelled"),
        "idle" => HostTexts.Get("StateIdle"),
        _ => state,
    };
}
