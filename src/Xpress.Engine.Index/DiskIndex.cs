using Xpress.Engine.Index.Places;
using Xpress.Engine.Index.Reading;
using Xpress.Engine.Index.Searching;

namespace Xpress.Engine.Index;

/// <summary>
/// La fachada del índice: los nombres de unos discos y carpetas, siempre en memoria. Se busca al momento en todos, también en los que no están
/// conectados. Se añade un sitio y él solo se lee, se pone al día y se guarda. Aquí no se decide nada: cada pieza hace lo suyo.
/// </summary>
internal sealed class DiskIndex : IAsyncDisposable
{
    private readonly PlaceShelf _places;

    public DiskIndex(IndexOptions options) : this(options, IFolderReader.ForThisSystem) { }

    internal DiskIndex(IndexOptions options, IFolderReader reader) => _places = new PlaceShelf(options, reader);

    /// <summary>Los sitios, en el orden en que se añadieron.</summary>
    public IReadOnlyList<PlaceInfo> Places => [.. _places.All.Select(p => p.Info())];

    /// <summary>Añade un disco (su raíz) o una carpeta. Vuelve enseguida: se lee por detrás.</summary>
    public Task<AddedPlace> AddAsync(string path, CancellationToken cancel = default) => _places.AddAsync(path, cancel);

    /// <summary>Deja de saber de un sitio. En el disco no se toca nada.</summary>
    public Task<bool> RemoveAsync(Guid id) => _places.RemoveAsync(id);

    /// <summary>Lee un sitio entero otra vez.</summary>
    public bool Refresh(Guid id)
    {
        var place = _places.Find(id);
        place?.Refresh();
        return place is not null;
    }

    public Found Search(IndexQuery query) => PlacesSearch.Run(_places.All, query);

    public ValueTask DisposeAsync() => _places.DisposeAsync();
}
