using Xpress.Engine.Copy.Next;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;
using Xpress.Engine.Explorer.Views;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Un explorador de archivos sin interfaz: ve cualquier disco del equipo, en tantos paneles como se quiera. Lo que el motor esté
/// copiando se ve encima, sin pedirlo. Todas las rutas son completas.
/// </summary>
internal sealed class FileExplorer
{
    private readonly FolderReader _reader;

    /// <param name="answerLimit">Cuánto se espera a que un disco conteste. Por defecto 30 s, como el motor.</param>
    public FileExplorer(CopyEngine engine, TimeSpan? answerLimit = null)
        : this(engine, new DeviceTable(engine.VolumeOf, root => new LocalDisk(root), answerLimit ?? TimeSpan.FromSeconds(30))) { }

    internal FileExplorer(CopyEngine engine, DeviceTable devices) => _reader = new FolderReader(devices, new CopyView(engine));

    /// <summary>Un panel nuevo en esa carpeta. No la lee hasta que se le pide.</summary>
    public Panel OpenPanel(string folder) => new(_reader, folder);

    /// <summary>
    /// Lo que hay en una carpeta y lo que va a llegar a ella. Una que aún no existe se puede abrir si se copia algo dentro.
    /// </summary>
    /// <exception cref="ArgumentException">La ruta no es completa.</exception>
    /// <exception cref="DirectoryNotFoundException">La carpeta no existe.</exception>
    /// <exception cref="InvalidOperationException">Su disco no está conectado.</exception>
    /// <exception cref="IOException">Su disco no contesta.</exception>
    public Task<Listing> ListAsync(string folder, ViewOptions? options = null) => _reader.ListAsync(folder, options ?? new ViewOptions());

    /// <summary>
    /// Busca por nombre en una carpeta y las de dentro, también lo que aún no ha llegado. Tarda lo que tarde en recorrerse: se puede cancelar.
    /// </summary>
    /// <param name="limit">Cuántos como mucho (hasta 5.000).</param>
    public Task<Found> SearchAsync(string query, string folder, int limit = 500, bool hidden = false, CancellationToken cancel = default) =>
        _reader.SearchAsync(query, folder, limit, hidden, cancel);
}
