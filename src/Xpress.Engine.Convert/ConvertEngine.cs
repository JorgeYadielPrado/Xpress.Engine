using Xpress.Engine.Convert.Carrying;
using Xpress.Engine.Convert.Drafts;
using Xpress.Engine.Convert.Jobs;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Convert.Previews;
using Xpress.Engine.Convert.Saving;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert;

/// <summary>
/// La fachada del motor de convertir: monta las piezas y le pasa a cada una lo suyo. No decide nada; lo que es de los trabajos se le pide a
/// su cola (<see cref="Queue"/>) y lo que se prepara, a su lista (<see cref="Drafts"/>).
/// </summary>
internal sealed class ConvertEngine : IAsyncDisposable
{
    private readonly ToolsSurvey _tools;
    private readonly Analyzer _analyzer;
    private readonly PreviewMaker _previews;
    private readonly DraftReader _reader;
    private readonly SavedFile<SavedDrafts> _drafts;

    public ConvertEngine(ConvertOptions options) : this(options, new ProcessTools(options)) { }

    internal ConvertEngine(ConvertOptions options, ITools tools)
    {
        var workFolder = Path.Combine(options.Folder, "work");
        WorkFolder.ForgetLeftovers(workFolder);
        var reader = new MediaReader(tools);
        var hardware = new Hardware(tools);
        _tools = new ToolsSurvey(tools, hardware);
        _analyzer = new Analyzer(reader);
        _previews = new PreviewMaker(tools, reader, workFolder);
        Queue = new JobQueue(new JobRunner(tools, reader, hardware, new OutputCheck(reader), workFolder), Saved("queue.json", SavedQueue.Empty), options.Time);
        _reader = new DraftReader(_analyzer, tools, () => Queue.Settings.Readers, options.Time);
        _drafts = Saved("drafts.json", SavedDrafts.Empty);
        Drafts = new DraftList(_drafts, _reader.Ask);
        Carrier = new QueueCarrier(Queue, Drafts, Saved("carried.json", Followed.Nothing));
        Queue.Start();
        _reader.Start(Drafts);

        SavedFile<T> Saved<T>(string name, T empty)
            where T : class => new(Path.Combine(options.Folder, name), empty);
    }

    public JobQueue Queue { get; }

    /// <summary>Se lleva a otro equipo la cola y lo que se prepara, y los trae.</summary>
    public QueueCarrier Carrier { get; }

    /// <summary>Lo que se prepara para convertir.</summary>
    public DraftList Drafts { get; }

    /// <summary>Los formatos que salen y qué admite cada uno, el de serie primero.</summary>
    public static IReadOnlyList<FormatInfo> Formats => FormatRules.All;

    /// <summary>Lo que se puede convertir de unas rutas, con lo de dentro de las carpetas.</summary>
    /// <param name="folders">Solo lo que lleve alguno de estos nombres en su ruta; sin ninguno, todo.</param>
    public static FoundFiles Find(IEnumerable<string> paths, IReadOnlyList<string>? folders, int most, CancellationToken cancel) => VideoFiles.Find(paths, folders, most, cancel);

    /// <summary>Con qué cuenta este equipo. La primera vez prueba las tarjetas, y tarda un momento.</summary>
    public Task<ToolsInfo> LookAtToolsAsync(CancellationToken cancel = default) => _tools.LookAsync(cancel);

    /// <summary>Qué hay en unos ficheros y, con lo que se quiere hacer, qué pistas irán, cuánto ocuparán y si se puede. En el mismo orden.</summary>
    /// <param name="requests">Su salida no se mira.</param>
    public Task<IReadOnlyList<Analysis>> AnalyzeAsync(IReadOnlyList<ConvertRequest> requests, CancellationToken cancel) =>
        _analyzer.AnalyzeAsync(requests, Queue.Settings.Readers, cancel);

    /// <summary>Un fotograma en JPEG, tal como quedará, con la marca y la letra de los subtítulos.</summary>
    /// <param name="second">En qué momento; null, hacia el principio, pasada la entrada.</param>
    /// <param name="sample">El texto con el que se enseña la letra; null, sin subtítulos.</param>
    public Task<Preview> PreviewAsync(string source, ConvertProfile profile, double? second, string? sample, CancellationToken cancel) =>
        _previews.MakeAsync(source, profile, second, sample, cancel);

    public async ValueTask DisposeAsync()
    {
        await _reader.DisposeAsync().ConfigureAwait(false);
        await _drafts.FlushAsync().ConfigureAwait(false);
        await Queue.DisposeAsync().ConfigureAwait(false);
        await Carrier.DisposeAsync().ConfigureAwait(false);
    }
}
