using Xpress.Engine.Convert.Jobs;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Convert.Previews;
using Xpress.Engine.Convert.Tools;

namespace Xpress.Engine.Convert;

/// <summary>
/// La fachada del motor de convertir: monta las piezas y le pasa a cada una lo suyo. No decide nada; lo que es de los trabajos se le pide a
/// su cola (<see cref="Queue"/>).
/// </summary>
internal sealed class ConvertEngine : IAsyncDisposable
{
    private readonly ToolsSurvey _tools;
    private readonly Analyzer _analyzer;
    private readonly PreviewMaker _previews;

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
        Queue = new JobQueue(new JobRunner(tools, reader, hardware, new OutputCheck(reader), workFolder), new JobStore(options.Folder), options.Time);
        Queue.Start();
    }

    public JobQueue Queue { get; }

    /// <summary>Los formatos que salen y qué admite cada uno, el de serie primero.</summary>
    public static IReadOnlyList<FormatInfo> Formats => FormatRules.All;

    /// <summary>Lo que se puede convertir de unas rutas, con lo de dentro de las carpetas.</summary>
    /// <param name="folders">Solo lo que lleve alguno de estos nombres en su ruta; sin ninguno, todo.</param>
    public static FoundFiles Find(IEnumerable<string> paths, IReadOnlyList<string>? folders, int most, CancellationToken cancel) => VideoFiles.Find(paths, folders, most, cancel);

    /// <summary>Con qué cuenta este equipo. La primera vez prueba las tarjetas, y tarda un momento.</summary>
    public Task<ToolsInfo> LookAtToolsAsync(CancellationToken cancel = default) => _tools.LookAsync(cancel);

    /// <summary>Qué hay en un fichero y, con lo que se quiere hacer, qué pistas irán, cuánto ocupará y si se puede.</summary>
    /// <param name="request">Su salida no se mira.</param>
    public Task<Analysis> AnalyzeAsync(ConvertRequest request, CancellationToken cancel) => _analyzer.AnalyzeAsync(request, cancel);

    /// <summary>Un fotograma en JPEG, tal como quedará, con la marca y la letra de los subtítulos.</summary>
    /// <param name="second">En qué momento; null, hacia el principio, pasada la entrada.</param>
    /// <param name="sample">El texto con el que se enseña la letra; null, sin subtítulos.</param>
    public Task<Preview> PreviewAsync(string source, ConvertProfile profile, double? second, string? sample, CancellationToken cancel) =>
        _previews.MakeAsync(source, profile, second, sample, cancel);

    public ValueTask DisposeAsync() => Queue.DisposeAsync();
}
