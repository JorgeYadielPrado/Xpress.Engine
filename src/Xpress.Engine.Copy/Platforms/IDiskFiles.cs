using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Copy.Platforms;

/// <summary>Lo que se hace con un fichero de un disco y cada sistema hace a su manera: asegurarlo, borrarlo, ocultarlo.</summary>
internal interface IDiskFiles
{
    /// <summary>Cada cuántos bytes escritos se vuelca al disco mientras se escribe (<see cref="long.MaxValue"/>: solo al final).</summary>
    public long FlushEvery { get; }

    /// <summary>
    /// Crea un fichero nuevo para escribirlo entero, en exclusiva y asíncrono. Con <see cref="WriteMode.Unbuffered"/>, posición,
    /// longitud y memoria de cada escritura van alineadas a <see cref="Alignment"/>; si el dispositivo no lo admite, lanza (al
    /// crearlo o al escribir) un error que reconoce <see cref="IIoErrors.IsUnbufferedRejected"/>.
    /// </summary>
    /// <param name="length">Lo que va a medir.</param>
    public SafeFileHandle Create(string path, long length, WriteMode mode);

    /// <summary>La alineación de una escritura sin caché: cubre los sectores de 512 B y de 4 KB.</summary>
    public const int Alignment = 4096;

    /// <summary>
    /// Copiar un fichero entero ya deja la fecha del origen (Windows). Ponerla otra vez fallaría en uno de solo lectura, que
    /// se copia de solo lectura.
    /// </summary>
    public bool CopyKeepsDate => false;

    /// <summary>Asegura en el dispositivo lo que el sistema tiene en caché de un fichero abierto.</summary>
    public void Flush(SafeFileHandle handle);

    /// <summary>
    /// Asegura en el dispositivo un fichero ya cerrado y su carpeta (que el renombrado sobreviva a un
    /// apagón): lo que se hace antes de quitar un origen.
    /// </summary>
    public void Secure(string path);

    /// <summary>
    /// Borra un fichero. Contesta si ya no está: un disco puede no reconocer el nombre con que él mismo lo
    /// lista, y entonces no lo borra ni da error. Si no se puede (permisos, ocupado), lanza.
    /// </summary>
    public bool DeleteFile(string path);

    /// <summary>Borra una carpeta vacía. Contesta si ya no está, como <see cref="DeleteFile"/>.</summary>
    public bool DeleteEmptyFolder(string path);

    /// <summary>Oculta un fichero del motor (la marca de sesión). En macOS y Linux ya lo oculta su punto inicial.</summary>
    public void Hide(string path);
}
