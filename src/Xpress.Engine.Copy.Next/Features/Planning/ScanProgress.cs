using System.Collections.Concurrent;

namespace Xpress.Engine.Copy.Next.Features.Planning;

/// <summary>
/// Por dónde va un recorrido. Lo escribe quien recorre y lo mira quien lo vigila: si deja de latir, el disco no contesta, y con esto se
/// sabe cuál y se aprovecha lo ya visto.
/// </summary>
internal sealed class ScanProgress
{
    private long _beats;

    public ConcurrentQueue<ScannedFile> Files { get; } = new();
    public ConcurrentQueue<ScanFailure> Failures { get; } = new();
    public ConcurrentQueue<ScannedFolder> Folders { get; } = new();

    /// <summary>Lo tirado que ya se recorrió entero.</summary>
    public ConcurrentDictionary<string, bool> Done { get; } = new(Paths.Comparer);

    /// <summary>Lo ya visto de lo que se está recorriendo.</summary>
    public ConcurrentQueue<string> SeenHere { get; private set; } = new();

    /// <summary>Se vio en un intento anterior de recorrer lo mismo: no se cuenta otra vez.</summary>
    public IReadOnlySet<string> Before { get; init; } = new HashSet<string>();

    /// <summary>Los destinos que se miran, parados mientras tanto. Lo suelta quien recorre o, si se le deja por colgado, quien lo vigila.</summary>
    public volatile IDisposable? Stopped;

    /// <summary>Lo tirado que se está recorriendo.</summary>
    public volatile string? Path;

    public void Start(string path)
    {
        SeenHere = new ConcurrentQueue<string>();
        Path = path;
        Beat();
    }

    /// <summary>El destino al que se le está preguntando qué tiene. Null: se lee el origen.</summary>
    public volatile object? Asking;

    public long Beats => Interlocked.Read(ref _beats);

    public void Beat() => Interlocked.Increment(ref _beats);
}
