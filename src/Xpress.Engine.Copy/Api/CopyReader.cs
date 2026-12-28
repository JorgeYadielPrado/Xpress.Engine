using Xpress.Engine.Copy.Core;
using Xpress.Engine.Copy.Features.Planning;
using Xpress.Engine.Copy.Features.Readers;
using Xpress.Engine.Copy.Features.Transfers;

namespace Xpress.Engine.Copy;

/// <summary>
/// La lectura de un disco de origen, vista por quien usa el motor. Es solo su disco y a quién pedirle las cosas. Lo que
/// se le ajusta vale mientras viva el motor, tenga trabajo o no.
/// </summary>
internal sealed class CopyReader
{
    /// <summary>Lo más que se lee a la vez de un disco: con más, cualquier disco va peor.</summary>
    public const int MaxParallel = 5;

    private readonly IInbox _inbox;
    private readonly SourceFinder _finder;

    internal CopyReader(string volume, IInbox inbox, SourceFinder finder)
    {
        Volume = volume;
        _inbox = inbox;
        _finder = finder;
    }

    /// <summary>El disco, como sale en <see cref="ReaderSnapshot"/>.</summary>
    public string Volume { get; }

    /// <summary>
    /// No empieza a leer nada más de este disco. Lo que ya se lee termina, y los demás discos de origen siguen.
    /// </summary>
    public void Pause() => _inbox.Post(new PauseReader(Volume, Paused: true));

    /// <summary>Vuelve a leer de él.</summary>
    public void Resume() => _inbox.Post(new PauseReader(Volume, Paused: false));

    /// <summary>
    /// Cancela lo que falta por leer de este disco, para todos sus destinos. Lo que se copia se corta y su parcial se
    /// quita. Contesta cuántas copias canceló.
    /// </summary>
    public Task<int> CancelAsync() => _inbox.AskAsync(new CancelVolume(Volume));

    /// <summary>
    /// Cuántos ficheros lee a la vez, de su disco y de cada uno que le ayuda: de 1 (por defecto) a <see cref="MaxParallel"/>.
    /// Los de más solo se leen para destinos que no tienen nada que escribir. Útil con discos sin cabezal (SSD).
    /// </summary>
    public void SetParallel(int parallel)
    {
        if (parallel is < 1 or > MaxParallel)
        {
            throw Texts.Error(m => new ArgumentOutOfRangeException(nameof(parallel), m), TextKey.ParallelOutOfRange, MaxParallel);
        }

        _inbox.Post(new SetParallel(Volume, parallel));
    }

    /// <summary>
    /// Otro disco con lo mismo (o parte) le ayuda: lee para los destinos que no tienen nada que escribir. Basta elegir
    /// el disco o cualquier carpeta por encima; la que tiene lo mismo se busca sola. Solo lee lo que tiene igual (nombre,
    /// tamaño y fecha), también de lo que se tire después. Si falla, lo lee este disco sin gastar intentos.
    /// </summary>
    public async Task<HelperAdded> AddHelperAsync(string folder)
    {
        var (full, disk) = await OtherDiskAsync(folder).ConfigureAwait(false);
        var wanted = Once((await _inbox.AskAsync(new CollectReads(Volume)).ConfigureAwait(false)).Open);
        if (wanted.Count == 0)
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.ReaderNothingPending);
        }

        var match = await _finder.FindAsync(Volume, disk, wanted, full).ConfigureAwait(false);
        if (match.Files.Count == 0)
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.HelperHasNothing);
        }

        if (!await _inbox.AskAsync(new AddHelper(Volume, disk, match.Folders, match.Files)).ConfigureAwait(false))
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.HelperAlreadyHelping);
        }

        return new HelperAdded(new ReaderHelper(disk, match.Folders.To), match.Files.Count, match.Files.Values.Sum(f => f.Length));
    }

    /// <summary>Deja de ayudarle (lo que ya lee, termina). Contesta false si no le ayudaba.</summary>
    /// <param name="volume">El disco que ayuda (<see cref="ReaderHelper.Volume"/>).</param>
    public Task<bool> RemoveHelperAsync(string volume) => _inbox.AskAsync(new RemoveHelper(Volume, volume));

    /// <summary>
    /// Lo que falta por leer de este disco se lee de otro con lo mismo, sin perder la cola ni lo entregado. Basta elegir
    /// el disco o cualquier carpeta por encima; la que tiene lo mismo se busca sola. Antes comprueba que está todo, igual
    /// (nombre, tamaño y fecha): si falta algo, no cambia nada y lo dice. Los ajustes de este disco pasan al nuevo.
    /// <para>Lo que se esté leyendo termina de leerse de este. Lo que se movía desde él ya no se borra, ni aquí ni
    /// en el nuevo.</para>
    /// </summary>
    /// <param name="ignoreDates">Vale la copia aunque tenga otra fecha (hay programas que no la conservan).</param>
    public async Task<SourceSwitch> SwitchToAsync(string folder, bool ignoreDates = false)
    {
        var (full, disk) = await OtherDiskAsync(folder).ConfigureAwait(false);
        var reads = await _inbox.AskAsync(new CollectReads(Volume)).ConfigureAwait(false);
        var (open, later) = (Once(reads.Open), Once(reads.Later));
        var needed = open.Count > 0 ? open : later;
        if (needed.Count == 0)
        {
            throw Texts.Error(m => new InvalidOperationException(m), TextKey.ReaderNothingPending);
        }

        var match = await _finder.FindAsync(Volume, disk, needed, full, ignoreDates).ConfigureAwait(false);
        var folders = match.Folders;
        List<string> missing = [.. needed.Where(f => !match.Files.ContainsKey(f.Path)).Select(f => Path.GetRelativePath(folders.From, f.Path))];
        if (missing.Count > 0)
        {
            return new SourceSwitch(folders.From, folders.To, 0, 0, missing);
        }
        // Lo que falló o no cupo cambia si está; si no, se volverá a buscar donde estaba.
        var files = new Dictionary<string, SourceFile>(await _finder.LookAsync(folders, disk, later, ignoreDates).ConfigureAwait(false), Paths.Comparer);
        foreach (var (path, there) in match.Files)
        {
            files[path] = there;
        }

        var (switched, bytes) = await _inbox.AskAsync(new SwitchSource(Volume, disk, folders, files)).ConfigureAwait(false);
        return new SourceSwitch(folders.From, folders.To, switched, bytes, []);
    }

    private async Task<(string Folder, string Disk)> OtherDiskAsync(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (DevicePath.IsAddress(folder) || DevicePath.IsAddress(Volume))
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(folder)), TextKey.ReaderNotAPhone);
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var disk = await _finder.DiskOfAsync(full).ConfigureAwait(false)
            ?? throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.ReaderFolderMissing, full);
        if (Paths.Comparer.Equals(disk, Volume))
        {
            throw Texts.Error(m => new ArgumentException(m, nameof(folder)), TextKey.ReaderSameDisk);
        }

        return (full, disk);
    }

    private static List<WantedFile> Once(IEnumerable<WantedFile> files) => [.. files.DistinctBy(f => f.Path, Paths.Comparer)];
}
