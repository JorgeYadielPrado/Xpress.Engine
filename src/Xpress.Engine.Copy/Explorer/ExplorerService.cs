using static Xpress.Engine.Copy.Internal.ExplorerPaths;

namespace Xpress.Engine.Copy.Internal;

/// <summary>
/// El explorador de los destinos: la memoria de cada dispositivo (<see cref="DeviceIndex"/>), las
/// carpetas vigiladas y las operaciones de mirar, buscar, crear, renombrar y borrar. Nunca toca lo
/// que se está copiando ni la raíz del dispositivo, ni sale de ella.
/// <para>Su candado es una hoja: dentro de él no se coge ningún otro. Por eso se puede pedir el
/// índice de un destino también con el candado del núcleo cogido.</para>
/// </summary>
internal sealed partial class ExplorerService(
    IExplorerHost host, EngineOptions options, IClock clock, IEngineIo io, Texts texts, CancellationToken shutdown)
{
    private readonly Lock _sync = new();
    // La memoria de cada destino (se crea al explorarlo) y las carpetas que se miran en él.
    private readonly Dictionary<Target, DeviceIndex> _indexes = [];
    private readonly Dictionary<Target, List<FolderWatch>> _watches = [];

    /// <summary>La memoria del destino si ya existe; no la crea. Se puede llamar con cualquier candado.</summary>
    public DeviceIndex? IndexOf(Target target)
    {
        lock (_sync) return _indexes.GetValueOrDefault(target);
    }

    /// <summary>
    /// La memoria del explorador de ese destino (se crea al explorarlo). Null si está desactivada.
    /// Si el dispositivo volvió en otra ruta, se empieza de cero.
    /// </summary>
    /// <summary>¿Este destino se explora en virtual (desde la memoria, sin tocar el dispositivo para mirar)?</summary>
    private bool IsVirtual(Target target) => IndexFor(target) is { IsVirtual: true };

    /// <summary>
    /// Con el explorador virtual, lo que la memoria sabe de esa ruta, sin tocar el dispositivo; null si no
    /// es virtual o la memoria no lo sabe.
    /// </summary>
    private bool? Remembered(Target target, string full, out DiskEntry? entry)
    {
        entry = null;
        return IndexFor(target) is { IsVirtual: true } index
            ? index.Remembers(RelativeFolder(TargetPaths.Root(target.Root), full), out entry) : null;
    }

    public DeviceIndex? IndexFor(Target target)
    {
        // Una carpeta de este equipo se lee del disco; un celular, por el explorador de su driver.
        if (!options.Explorer.Cache) return null;
        if (!target.Driver.Capabilities.FileSystem && BrowserOf(target) is null) return null;
        DeviceIndex? old = null;
        DeviceIndex? result;
        lock (_sync)
        {
            var depth = target.IndexDepth;
            var root = TargetPaths.Root(target.Root);
            var current = _indexes.GetValueOrDefault(target);
            if (depth == IndexDepth.Off)
            {
                old = current;
                _indexes.Remove(target);
                result = null;
            }
            else if (current is not null && Planner.PathComparer.Equals(current.Root, root) && current.Depth == depth)
            {
                result = current;
            }
            else
            {
                old = current;
                result = BuildIndex(target, root, depth);
                _indexes[target] = result;
            }
        }
        // Fuera del candado: el lector de fondo del índice viejo se para sin bloquear a nadie.
        old?.Dispose();
        return result;
    }

    /// <summary>
    /// Con <see cref="ExplorerOptions.RecordOutsideDeletes"/>: cada destino conectado mantiene su índice
    /// (solo hasta la profundidad configurada) para saber qué hay, y un watcher recursivo sobre todo
    /// el dispositivo que solo escucha (no lee): lo de fuera se nota también en carpetas nunca abiertas.
    /// Así el indexado nunca compite con la copia. Lo llama la reconexión cada segundo.
    /// </summary>
    public void WatchDevices(ISet<Target> alive, ISet<Target>? unsure = null)
    {
        if (!options.Explorer.Cache) return;
        foreach (var target in host.TargetsSnapshot())
        {
            // La sonda tardó (un celular ocupado, un disco saturado): no es desconectado. El índice se
            // queda con lo que sabe y sigue; tirarlo lo haría empezar de cero cada vez.
            if (target.IsConnected && unsure?.Contains(target) == true) continue;
            if (!target.IsConnected || !alive.Contains(target))
            {
                // Desconectado: se suelta el lector de fondo y lo que sabía (puede volver en otra ruta).
                Drop(target)?.Dispose();
                continue;
            }
            IndexFor(target)?.Prime();
        }
    }

    /// <summary>
    /// Cambia la profundidad de indexado de un destino en caliente: se suelta el índice viejo y se
    /// empieza otro con la nueva. No toca el trabajo ni la E/S de la copia.
    /// </summary>
    public void SetIndexDepth(Target target, IndexDepth depth)
    {
        if (!host.IsRegistered(target)) return;
        DeviceIndex? old;
        lock (_sync)
        {
            if (target.IndexDepth == depth) return;
            target.IndexDepth = depth;
            old = _indexes.GetValueOrDefault(target);
            _indexes.Remove(target);
        }
        old?.Dispose();
        if (depth != IndexDepth.Off && target.IsConnected) IndexFor(target)?.Prime();
    }

    /// <summary>Cambia las carpetas que no se indexan: si cambian, el índice se rehace con ellas.</summary>
    public void SetIndexSkip(Target target, IReadOnlyList<string> folders)
    {
        if (!host.IsRegistered(target)) return;
        var clean = folders.Select(f => f.Trim().Trim('/', '\\')).Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        DeviceIndex? old;
        lock (_sync)
        {
            if (target.IndexSkip.SequenceEqual(clean, StringComparer.OrdinalIgnoreCase)) return;
            target.IndexSkip = clean;
            old = _indexes.GetValueOrDefault(target);
            _indexes.Remove(target);
        }
        old?.Dispose();
        if (target.IndexDepth != IndexDepth.Off && target.IsConnected) IndexFor(target)?.Prime();
    }

    /// <summary>Activa o quita el explorador virtual: si cambia, el índice se rehace.</summary>
    public void SetVirtualExplorer(Target target, bool on)
    {
        if (!host.IsRegistered(target)) return;
        DeviceIndex? old;
        lock (_sync)
        {
            if (target.VirtualExplorer == on) return;
            target.VirtualExplorer = on;
            old = _indexes.GetValueOrDefault(target);
            _indexes.Remove(target);
        }
        old?.Dispose();
        if (target.IndexDepth != IndexDepth.Off && target.IsConnected) IndexFor(target)?.Prime();
    }

    /// <summary>Al cerrar el engine: se para el lector de fondo de cada índice; no queda nada abierto.</summary>
    public void DisposeAll()
    {
        List<DeviceIndex> indexes;
        lock (_sync)
        {
            indexes = [.. _indexes.Values];
            _indexes.Clear();
        }
        foreach (var index in indexes) index.Dispose();
    }

    private DeviceIndex? Drop(Target target)
    {
        lock (_sync) return _indexes.Remove(target, out var index) ? index : null;
    }

    /// <summary>
    /// Empieza a vigilar una carpeta del dispositivo (sin sus subcarpetas). Hay que liberarla al
    /// dejar de mirarla.
    /// </summary>
    public FolderWatch Watch(Target target, string folder)
    {
        EnsureConnected(target, texts);
        var dir = Resolve(target, folder, allowRoot: true, texts);
        // Sin carpeta de este equipo no hay nada que vigilar: quien la muestra la relee de vez en cuando.
        // Con el explorador virtual se mira en la memoria, nunca en el dispositivo; si no la conoce, ya
        // lo dirá Browse.
        var browser = BrowserOf(target);
        var exists = Remembered(target, dir, out var known) is { } remembered ? remembered && known is not { IsFolder: false }
            : browser is null ? Directory.Exists(dir)
            : IsVirtual(target) || DriverPath(target, dir).Length == 0 || browser.Entry(DriverPath(target, dir)) is { IsFolder: true };
        if (!exists) throw texts.Error(m => new DirectoryNotFoundException(m), MessageCode.FolderGone);
        var rel = RelativeFolder(TargetPaths.Root(target.Root), dir);
        var index = IndexFor(target);
        var watch = new FolderWatch(rel, dir, options.Explorer.WatchFolders && browser is null,
            onChange: name => index?.OutsideChange(rel, name),
            onDispose: w => { lock (_sync) _watches.GetValueOrDefault(target)?.Remove(w); });
        lock (_sync)
        {
            if (!_watches.TryGetValue(target, out var list)) _watches[target] = list = [];
            list.Add(watch);
        }
        return watch;
    }

    /// <summary>
    /// ¿El destino está? Para el índice: un driver que falla al preguntarlo (un celular) cuenta como
    /// «no está» en vez de tumbar el lector de fondo.
    /// </summary>
    private static bool Connected(Target target)
    {
        try { return target.IsConnected && target.RootExists; }
        catch (Exception e) when (e is not OperationCanceledException) { return false; }
    }

    /// <summary>Bajo el candado propio: crea la memoria del explorador y la engancha a sus eventos.</summary>
    private DeviceIndex BuildIndex(Target target, string root, IndexDepth depth)
    {
        var index = new DeviceIndex(clock, root, depth, options.Explorer.CacheMaxFolders,
            connected: () => Connected(target),
            // Un celular hace una sola operación a la vez: su índice tampoco lee mientras se borra.
            busy: target.Driver.Capabilities.FileSystem
                ? () => host.IsWriting(target)
                : () => host.IsWriting(target) || host.IsDeleting(target),
            ownLive: full => host.HasLiveAt(target, full),
            texts,
            shutdown,
            BrowserOf(target),
            target.IndexSkip,
            target.VirtualExplorer);
        // Lo que cambia en una carpeta se avisa a quien la mira (y a las que la contienen, por su tamaño).
        index.FolderChanged += folder =>
        {
            lock (_sync)
                foreach (var w in _watches.GetValueOrDefault(target) ?? [])
                    if (Planner.PathComparer.Equals(w.Folder, folder)) w.Bump();
        };
        if (options.Explorer.RecordOutsideDeletes)
        {
            // El dispositivo entero, no solo lo abierto: lo borrado en una carpeta que nunca se abrió
            // también deja de contar (si se entregó en la sesión) y va al historial.
            index.WatchesDevice = options.Explorer.WatchFolders;
            index.DeletedUnknown += rels =>
            {
                // Sin candados (es disco): lo que vuelve a estar no se olvida.
                var root = target.Root;
                var gone = rels.Where(r => !File.Exists(TargetPaths.Combine(root, r)) && !Directory.Exists(TargetPaths.Combine(root, r))).ToList();
                if (gone.Count > 0) host.Missing(target, gone);
            };
            // Lo borrado antes de que el vigilante empezara (al enganchar, tras una duda de la sonda o
            // al perder avisos) no llegó como aviso: se mira si lo entregado sigue en el disco.
            index.DeviceWatchStarted += () =>
            {
                var root = TargetPaths.Root(target.Root);
                var delivered = host.ViewUnder(target, WithSeparator(root)).Delivered;
                var gone = delivered.Where(r => !File.Exists(TargetPaths.Combine(root, r))).ToList();
                if (gone.Count > 0) host.Missing(target, gone);
            };
        }
        if (options.Explorer.RecordOutsideDeletes)
            index.DeletedOutside += gone =>
            {
                // Un aviso tardío puede referirse a una ruta que el engine ya volvió a copiar: lo que
                // vuelve a estar en el disco no se olvida. Se mira sin candados (es disco).
                var root = target.Root;
                var back = gone.Where(g => File.Exists(TargetPaths.Combine(root, g.Rel))).Select(g => g.Rel).ToHashSet(Planner.PathComparer);
                host.DeletedOutside(target, gone, back);
            };
        if (options.Explorer.RecordOutsideCopies)
        {
            index.MinOutsideCopy = options.Explorer.OutsideCopyMinBytes;
            index.CopiedOutside += arrived => host.CopiedOutside(target, arrived);
        }
        return index;
    }
}
