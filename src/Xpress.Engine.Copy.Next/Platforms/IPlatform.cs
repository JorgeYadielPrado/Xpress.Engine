using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Next.Platforms;

/// <summary>
/// Lo que cambia de un sistema a otro. Cada sistema lo implementa en su carpeta
/// (<c>Platforms/Windows</c>, <c>Platforms/MacOS</c>, <c>Platforms/Linux</c>); fuera de
/// <c>Platforms/</c> nadie pregunta en qué sistema corre (lo vigila <c>ArchitectureTests</c>).
/// </summary>
internal interface IPlatform
{
    /// <summary>Cómo se comparan las rutas: sin distinguir mayúsculas donde el sistema no las distingue.</summary>
    StringComparer PathComparer { get; }

    /// <summary>Lo mismo que <see cref="PathComparer"/>, para comparar cadenas.</summary>
    StringComparison PathComparison { get; }

    /// <summary>Cada cuántos bytes escritos se vuelca al disco mientras se escribe (<see cref="long.MaxValue"/>: solo al final).</summary>
    long FlushEvery { get; }

    /// <summary>Asegura en el dispositivo lo que el sistema tiene en caché de un fichero abierto.</summary>
    void Flush(SafeFileHandle handle);

    /// <summary>
    /// Asegura en el dispositivo un fichero ya cerrado y su carpeta (que el renombrado sobreviva a un
    /// apagón): lo que se hace antes de quitar un origen.
    /// </summary>
    void Secure(string path);

    /// <summary>
    /// Borra un fichero. Contesta si ya no está: un disco puede no reconocer el nombre con que él mismo lo
    /// lista, y entonces no lo borra ni da error. Si no se puede (permisos, ocupado), lanza.
    /// </summary>
    bool DeleteFile(string path);

    /// <summary>Borra una carpeta vacía. Contesta si ya no está, como <see cref="DeleteFile"/>.</summary>
    bool DeleteEmptyFolder(string path);

    /// <summary>La raíz del volumen de una ruta completa.</summary>
    string VolumeRootOf(string fullPath);

    /// <summary>RAM libre del sistema en bytes, o null si no se sabe.</summary>
    long? AvailableRam();

    /// <summary>
    /// El código si un error de E/S (su <see cref="Exception.HResult"/>) es definitivo: repetir escribiría
    /// lo mismo para fallar igual. Null si merece reintento. Se decide por el código, nunca por el dispositivo.
    /// </summary>
    ReasonCode? PermanentError(int hresult);

    /// <summary>
    /// El error dice que el camino al fichero se cortó (red caída, servidor que no responde, recurso que
    /// desaparece): no es culpa del fichero, y no se gasta un intento por él sin mirar antes qué se cayó.
    /// </summary>
    bool IsNetworkError(int hresult);

    /// <summary>Oculta un fichero del motor (la marca de sesión). En macOS y Linux ya lo oculta su punto inicial.</summary>
    void Hide(string path);
}

/// <summary>El sistema en que corre el motor: el único sitio que lo pregunta.</summary>
internal static class Platform
{
    public static IPlatform Current { get; } =
        OperatingSystem.IsWindows() ? new Windows.WindowsPlatform()
        : OperatingSystem.IsMacOS() ? new MacOS.MacPlatform()
        : new Linux.LinuxPlatform();
}

/// <summary>La RAM libre del sistema, según cada sistema.</summary>
internal sealed class SystemMemory : IMemoryProbe
{
    public static SystemMemory Instance { get; } = new();

    private SystemMemory()
    {
    }

    public long? AvailableRam() => Platform.Current.AvailableRam();
}
