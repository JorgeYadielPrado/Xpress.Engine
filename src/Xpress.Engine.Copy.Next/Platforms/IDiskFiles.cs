using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Next.Platforms;

/// <summary>Lo que se hace con un fichero de un disco y cada sistema hace a su manera: asegurarlo, borrarlo, ocultarlo.</summary>
internal interface IDiskFiles
{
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

    /// <summary>Oculta un fichero del motor (la marca de sesión). En macOS y Linux ya lo oculta su punto inicial.</summary>
    void Hide(string path);
}
