namespace Xpress.Engine.Copy.Platforms;

/// <summary>
/// Lo que cambia de un sistema a otro. Cada sistema lo implementa en su carpeta
/// (<c>Platforms/Windows</c>, <c>Platforms/MacOS</c>, <c>Platforms/Linux</c>); fuera de
/// <c>Platforms/</c> nadie pregunta en qué sistema corre. Cada pieza recibe solo la parte que usa
/// (<see cref="IDiskFiles"/>, <see cref="IIoErrors"/>, <see cref="IDiskSpace"/>, <see cref="IVolumes"/>, <see cref="IMemoryProbe"/>, <see cref="IKeepAwake"/>,
/// <see cref="IPages"/>).
/// </summary>
internal interface IPlatform : IDiskFiles, IIoErrors, IDiskSpace, IVolumes, IMemoryProbe, IKeepAwake, IPages
{
    /// <summary>Cómo se comparan las rutas: sin distinguir mayúsculas donde el sistema no las distingue.</summary>
    public StringComparer PathComparer { get; }

    /// <summary>Lo mismo que <see cref="PathComparer"/>, para comparar cadenas.</summary>
    public StringComparison PathComparison { get; }

    /// <summary>Si un nombre con un punto delante ya está oculto.</summary>
    public bool HidesByName { get; }
}

/// <summary>
/// El sistema en que corre el motor: el único sitio que lo pregunta. Solo lo leen quien monta el motor
/// (<see cref="Composition"/>) y <see cref="Paths"/>; las piezas lo reciben por el constructor (lo vigila
/// <c>ArchitectureTests</c>).
/// </summary>
internal static class Platform
{
    public static IPlatform Current { get; } =
        OperatingSystem.IsWindows() ? new Windows.WindowsPlatform()
        : OperatingSystem.IsMacOS() ? new MacOS.MacPlatform()
        : new Linux.LinuxPlatform();
}
