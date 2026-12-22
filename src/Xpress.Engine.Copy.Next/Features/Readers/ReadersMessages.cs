using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Features.Planning;

namespace Xpress.Engine.Copy.Next.Features.Readers;

/// <summary>Dos carpetas con lo mismo dentro.</summary>
internal sealed record FolderPair(string From, string To)
{
    /// <summary>Dónde está en <see cref="To"/> lo que en <see cref="From"/> está en <paramref name="path"/>. Null si no es de ahí.</summary>
    public string? Map(string path) => Paths.IsUnder(From, path) ? Path.Combine(To, Path.GetRelativePath(From, path)) : null;
}

/// <summary>Un fichero que se busca en otra copia.</summary>
/// <param name="LastWriteUtc">Su fecha, si se sabe.</param>
internal sealed record WantedFile(string Path, long Length, DateTime? LastWriteUtc);

/// <summary>Pausa o sigue la lectura de un disco de origen.</summary>
internal sealed record PauseReader(string Volume, bool Paused) : ICommand;

/// <summary>Le toca quitar la pausa de ese disco (lo entrega el temporizador central).</summary>
internal sealed record ReaderPauseDue(string Volume) : ICommand;

/// <summary>Cuántos ficheros se leen a la vez de un disco de origen, y de cada uno que le ayuda.</summary>
internal sealed record SetParallel(string Volume, int Parallel) : ICommand;

/// <summary>Otro disco ayuda a leer lo de uno. Contesta false si ya le ayudaba.</summary>
/// <param name="Files">Lo que ya se sabe que tiene, por la ruta del original.</param>
internal sealed record AddHelper(string Volume, string Disk, FolderPair Folders, IReadOnlyDictionary<string, SourceFile> Files) : IRequest<bool>;

/// <summary>Deja de ayudar. Contesta false si no ayudaba.</summary>
internal sealed record RemoveHelper(string Volume, string Disk) : IRequest<bool>;

/// <summary>Cambió cómo se lee un disco de origen: así queda.</summary>
/// <param name="Helpers">Los discos que le ayudan.</param>
internal sealed record ReaderChanged(string Volume, bool Paused, int Parallel, IReadOnlyList<string> Helpers) : IFact;

/// <summary>Un ayudante tiene estos ficheros, por la ruta del original.</summary>
internal sealed record HelperHas(string Volume, string Disk, IReadOnlyDictionary<string, SourceFile> Files) : IFact;

/// <summary>Un ayudante falló varias lecturas seguidas y ya no ayuda.</summary>
internal sealed record HelperGaveUp(string Volume, string Disk) : IFact;

/// <summary>Mirar qué tiene un ayudante de lo que acaba de llegar (E/S: su trabajador).</summary>
internal sealed record LookInHelper(string Volume, string Disk, FolderPair Folders, IReadOnlyList<WantedFile> Files) : IEffect;

/// <summary>Lo que tenía.</summary>
internal sealed record HelperLooked(string Volume, string Disk, IReadOnlyDictionary<string, SourceFile> Files) : ICommand;

/// <summary>Lo que se va a leer de un disco de origen.</summary>
internal sealed record CollectReads(string Volume) : IRequest<ReadsDraft>;

/// <summary>Cada feature apunta en <paramref name="Draft"/> lo suyo que se lea de ese disco.</summary>
internal sealed record CollectingReads(ReadsDraft Draft) : IFact;

/// <summary>Lo que se va recogiendo. Un fichero puede salir una vez por destino.</summary>
internal sealed class ReadsDraft(string volume)
{
    public string Volume { get; } = volume;

    /// <summary>Lo que está en camino.</summary>
    public List<WantedFile> Open { get; } = [];

    /// <summary>Lo que falló o no cupo: se leería de ahí si se vuelve a copiar.</summary>
    public List<WantedFile> Later { get; } = [];

    /// <summary>Lo de después que esté en este disco.</summary>
    public void AddLater(IEnumerable<WantedFile> files) => Later.AddRange(files.Where(f => Paths.IsUnder(Volume, f.Path)));
}
