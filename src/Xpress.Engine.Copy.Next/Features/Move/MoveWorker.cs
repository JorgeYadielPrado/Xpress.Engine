using System.Threading.Channels;
using Xpress.Engine.Copy.Next.Core;
using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Features.Move;

/// <summary>
/// La E/S de mover: comprueba, asegura y quita orígenes, unos pocos a la vez y con plazo
/// (<paramref name="limit"/>). Contesta siempre. Lo que no se puede comprobar no se quita.
/// </summary>
internal sealed class MoveWorker(ProbeKit kit, IRecycleBin? recycleBin, IIoThrottle? throttle, TimeSpan limit, CancellationToken closing)
{
    private const int AtOnce = 4;
    private static readonly TimeSpan DateTolerance = TimeSpan.FromSeconds(2);   // FAT guarda la hora de 2 en 2 segundos

    private readonly Channel<Func<Task>> _queue = Channel.CreateUnbounded<Func<Task>>();

    public void Register(Routes routes)
    {
        routes.Effect<VerifyMoved>(verify => _queue.Writer.TryWrite(() => VerifyAsync(verify)));
        routes.Effect<RemoveSource>(remove => _queue.Writer.TryWrite(() => RemoveAsync(remove)));
        for (var i = 0; i < AtOnce; i++) kit.Work.Track(RunAsync());
    }

    private async Task RunAsync()
    {
        await Task.Yield();   // fuera del hilo del coordinador
        try
        {
            await foreach (var next in _queue.Reader.ReadAllAsync(closing).ConfigureAwait(false)) await next().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested)
        {
            return;   // el motor se cierra: lo que no se quitó se queda
        }
    }

    private async Task VerifyAsync(VerifyMoved verify)
    {
        var (answered, keep) = await kit.TryAsync(() => new Answer(Check(verify.Source)), limit).ConfigureAwait(false);
        // Sin respuesta, o con un error de disco: no se sabe, se queda.
        kit.Inbox.Post(new MovedVerified(verify.Entry, answered && keep is not null ? keep.Keep : ReasonCode.MoveIncomplete));
    }

    private sealed record Answer(ReasonCode? Keep, string? Detail = null);

    private ReasonCode? Check(MovedSource source)
    {
        var now = new FileInfo(source.Path);
        if (!now.Exists) return ReasonCode.SourceMissing;
        if (now.Length != source.Length || now.LastWriteTimeUtc != source.LastWriteUtc) return ReasonCode.SourceChangedBeforeRemoval;
        foreach (var destination in source.Destinations)
        {
            var there = new FileInfo(destination);
            if (!there.Exists || there.Length != source.Length || (there.LastWriteTimeUtc - source.LastWriteUtc).Duration() > DateTolerance)
                return ReasonCode.MoveIncomplete;
            if (IsSameFile(source.Path, destination)) return ReasonCode.MoveIncomplete;
        }
        // Los pequeños no se aseguran al copiarlos: un apagón tras quitar el origen lo dejaría sin copia.
        foreach (var destination in source.Destinations)
        {
            throttle?.BeforeSecure(destination);
            Platform.Current.Secure(destination);
        }
        return null;
    }

    /// <summary>
    /// El «destino» es el propio origen visto por otro camino (un enlace, otro punto de montaje): quitarlo
    /// sería perder el único. Con el origen abierto en exclusiva, abrir el mismo fichero otra vez falla.
    /// </summary>
    private static bool IsSameFile(string source, string destination)
    {
        using var only = File.OpenHandle(source, FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            using var other = File.OpenHandle(destination, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;   // es el mismo, o no se puede ni leer: se queda
        }
    }

    private async Task RemoveAsync(RemoveSource remove)
    {
        if (closing.IsCancellationRequested)
        {
            kit.Inbox.Post(new SourceRemovalDone(remove.Entry, ReasonCode.EngineClosed, null));
            return;
        }
        var recycle = remove.Options.Removal == SourceRemoval.Recycle;
        var (answered, done) = await kit.TryAsync(() =>
        {
            // Lo último antes de quitarlo: que siga siendo el que se comprobó.
            var now = new FileInfo(remove.Source.Path);
            if (!now.Exists || now.Length != remove.Source.Length || now.LastWriteTimeUtc != remove.Source.LastWriteUtc)
                return new Answer(ReasonCode.SourceChangedBeforeRemoval);
            if (Remove(remove.Source.Path, recycle) is { } error) return new Answer(ReasonCode.RemoveFailed, error);
            if (remove.Options.RemoveEmptyFolders) RemoveEmptyFolders(remove.Source, recycle);
            return new Answer(null);
        }, limit).ConfigureAwait(false);
        kit.Inbox.Post(!answered || done is null
            ? new SourceRemovalDone(remove.Entry, ReasonCode.RemoveFailed, null)
            : new SourceRemovalDone(remove.Entry, done.Keep, done.Detail));
    }

    /// <summary>Quita un fichero o una carpeta vacía. Null si se pudo; si no, el mensaje del error.</summary>
    private string? Remove(string path, bool recycle)
    {
        try
        {
            if (recycle) recycleBin!.Recycle(path);
            else if (!(Directory.Exists(path) ? Platform.Current.DeleteEmptyFolder(path) : Platform.Current.DeleteFile(path))) return path;
            return null;
        }
        catch (Exception e) when (recycle || e is IOException or UnauthorizedAccessException)
        {
            return e.Message;   // la papelera es del cliente: cualquier error suyo deja el origen donde estaba
        }
    }

    /// <summary>De abajo arriba hasta la carpeta tirada, incluida. Nunca una con algo dentro ni la raíz de un volumen.</summary>
    private void RemoveEmptyFolders(MovedSource source, bool recycle)
    {
        if (source.Drop is not { } drop) return;   // se tiró un fichero suelto: su carpeta no es nuestra
        var top = Path.TrimEndingDirectorySeparator(drop);
        for (var folder = Path.GetDirectoryName(source.Path);
             folder is not null && (Paths.Comparer.Equals(folder, top) || Paths.IsUnder(top, folder));
             folder = Path.GetDirectoryName(folder))
        {
            if (Path.GetDirectoryName(folder) is null || Paths.Comparer.Equals(folder, Path.TrimEndingDirectorySeparator(source.Volume))) return;
            try
            {
                if (!Directory.Exists(folder) || Directory.EnumerateFileSystemEntries(folder).Any()) return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return;   // no se puede mirar: se queda
            }
            if (Remove(folder, recycle) is not null) return;
        }
    }
}
