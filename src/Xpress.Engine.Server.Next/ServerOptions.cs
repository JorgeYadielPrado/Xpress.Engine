using Xpress.Engine.Server.Next.Modules.Copy;
using Xpress.Engine.Server.Next.Modules.Copy.Shared.Devices;

namespace Xpress.Engine.Server.Next;

/// <summary>Con qué arranca el servidor.</summary>
/// <param name="Port">Dónde escucha, solo en este equipo. 0: uno libre.</param>
/// <param name="DataFolder">Dónde guarda lo suyo cada módulo.</param>
/// <param name="Devices">De dónde salen los dispositivos.</param>
/// <param name="Pipe">Por dónde pide copias la shell; null, no puede.</param>
/// <param name="ParentId">La app que lo arrancó: si muere de golpe, el servidor se cierra.</param>
internal sealed record ServerOptions(int Port, string DataFolder, DeviceSource Devices, string? Pipe = null, int? ParentId = null)
{
    /// <summary>La carpeta de datos de siempre. Hasta el corte no es la de la app de hoy: lo que hay en ella tiene otra forma.</summary>
    private static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Xpress Engine Next");

    private static string DefaultPipe => OperatingSystem.IsWindows() ? "Xpress.Engine"
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".xpress", "engine.pipe");

    public CopyModuleOptions ForCopy => new(Path.Combine(DataFolder, "copy"), Devices, Pipe, SlowIo.FromEnvironment());

    /// <summary><c>[--port 5199] [--data carpeta] [--parent pid] [--pipe [nombre]]</c></summary>
    public static ServerOptions Parse(string[] args)
    {
        return new ServerOptions(
            int.TryParse(After("--port"), out var port) ? port : 5199,
            After("--data") ?? DefaultFolder,
            DeviceSource.System,
            args.Contains("--pipe") ? After("--pipe") ?? DefaultPipe : null,
            int.TryParse(After("--parent"), out var parent) ? parent : null);

        string? After(string name) =>
            Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1] : null;
    }
}
