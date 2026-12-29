using Xpress.Engine.Copy;
using Xpress.Engine.Explorer.Copies;
using Xpress.Engine.Explorer.Devices;

namespace Xpress.Engine.Explorer.Changes;

/// <summary>Lo que hay que hacer para pegar en una carpeta.</summary>
internal sealed class PastePlan
{
    /// <summary>Cada cosa y su sitio. Al mover dentro del disco puede ser una carpeta entera.</summary>
    public List<(Item Item, string To)> Pieces { get; } = [];

    /// <summary>Las carpetas que hay que crear: las vacías y, al mover dentro del disco, las que se juntan. Nadie más las crea.</summary>
    public List<string> EmptyFolders { get; } = [];

    /// <summary>Las del origen por las que se pasó, de arriba abajo: al mover se quitan si quedan vacías.</summary>
    public List<Item> SourceFolders { get; } = [];
}

/// <summary>Decide a dónde va cada cosa que se pega y con qué nombre. Mira los discos; no cambia nada.</summary>
internal sealed class PastePlanner(DeviceTable devices, CopyView copies)
{
    /// <param name="whole">Una carpeta que no está allí va entera, sin mirar dentro; salvo que llegue otra con su nombre, y haya que juntarlas.</param>
    /// <param name="tally">Donde se apunta lo que no se va a pegar.</param>
    public async Task<PastePlan> PlanAsync(IReadOnlyList<string> sources, string folder, PasteOptions options, bool whole, Tally tally, CancellationToken cancel)
    {
        var plan = new PastePlan();
        var open = new Queue<(Item Folder, string To, bool IsNew, bool IsMerged)>();
        var arriving = new Dictionary<string, (Item Item, bool IsNew, int Piece)>(Paths.Comparer);   // lo que ya se decidió que llega, por su sitio
        var repeated = Repeated(sources);
        var there = await ThereAsync(folder, canBeMissing: options.Apart != Apart.No).ConfigureAwait(false);
        var names = new FreeNames(there.Keys);
        foreach (var path in sources)
        {
            cancel.ThrowIfCancellationRequested();
            var isHere = Paths.Comparer.Equals(FilePath.Parent(path), folder);
            if (isHere && options.Move)
            {
                continue;   // ya está donde se quiere
            }

            if (await devices.Of(path).CheckAsync(path).ConfigureAwait(false) is not { } item)
            {
                tally.Expect(1);
                tally.Failed(path, Texts.Format(TextKey.FileGone, FilePath.Name(path)), files: 1);
                continue;
            }
            var name = FilePath.Name(path);
            if (Refusal(path, folder, options.Move, whole) is { } refusal)
            {
                NotPasted(item, refusal);
                continue;
            }
            if (isHere || options.Existing == Existing.KeepBoth || !names.IsTaken(name))
            {
                Put(item, FilePath.Join(folder, names.Take(name, item.IsFolder)), null, isMerged: options.Existing != Existing.KeepBoth && repeated.Contains(Paths.Fold(name)));
            }
            else
            {
                Put(item, FilePath.Join(folder, name), Find(there, name), isMerged: repeated.Contains(Paths.Fold(name)));
            }
        }
        while (open.TryDequeue(out var next))
        {
            cancel.ThrowIfCancellationRequested();
            plan.SourceFolders.Add(next.Folder);
            IReadOnlyList<Item> inside;
            try
            {
                inside = await devices.Of(next.Folder.Path).ListAsync(next.Folder.Path).ConfigureAwait(false) ?? [];
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException and not NoAnswerException)
            {
                tally.Expect(1);
                tally.Failed(next.Folder.Path, e.Message, files: 1);   // esa no; las demás sí
                continue;
            }
            if (next.IsNew && (whole || inside.Count == 0))
            {
                plan.EmptyFolders.Add(next.To);
            }

            var already = next.IsNew ? [] : await ThereAsync(next.To).ConfigureAwait(false);
            foreach (var item in inside.Where(i => !Paths.IsEngineFile(i.Path)))
            {
                var name = FilePath.Name(item.Path);
                Put(item, FilePath.Join(next.To, name), Find(already, name), next.IsMerged);
            }
        }
        return plan;

        static Item? Find(Dictionary<string, Item> items, string name) => items.TryGetValue(Paths.Fold(name), out var item) ? item : null;

        void Put(Item item, string to, Item? already, bool isMerged)
        {
            var joins = item is { IsFolder: true, IsLink: false };
            if (arriving.TryGetValue(Paths.Fold(to), out var first))
            {
                PutAfter(first, item, to);
            }
            else if (joins && already is { IsFolder: true, IsLink: false })
            {
                Open(item, to, isNew: false, isMerged);
            }
            else if (already is not null && options.Existing == Existing.Skip)
            {
                tally.Skipped();
            }
            else if (already is { } other && (item.IsFolder || other.IsFolder))
            {
                NotPasted(item, TextKey.AlreadyExists);
            }
            else if (joins && (!whole || isMerged))
            {
                Open(item, to, isNew: true, isMerged);
            }
            else if (item is { IsFolder: true, IsLink: true } && !whole)
            {
                NotPasted(item, TextKey.LinkNotCopied);
            }
            else
            {
                arriving[Paths.Fold(to)] = (item, true, plan.Pieces.Count);
                plan.Pieces.Add((item, to));
                tally.Expect(1, item.Length);
            }
        }

        void Open(Item item, string to, bool isNew, bool isMerged)
        {
            arriving.TryAdd(Paths.Fold(to), (item, isNew, -1));
            open.Enqueue((item, to, isNew, isMerged));
        }

        // Otro de los que se pegan ya va a ese sitio. El que no entra se queda donde estaba: no se quita nada que no haya llegado.
        void PutAfter((Item Item, bool IsNew, int Piece) first, Item item, string to)
        {
            if (first.Piece < 0 && item is { IsFolder: true, IsLink: false })
            {
                Open(item, to, first.IsNew, isMerged: true);
            }
            else if (item.IsFolder || first.Item.IsFolder)
            {
                NotPasted(item, TextKey.AlreadyExists);
            }
            else
            {
                tally.Skipped();
                if (options.Existing != Existing.Skip)
                {
                    arriving[Paths.Fold(to)] = first with { Item = item };
                    plan.Pieces[first.Piece] = (item, to);
                    tally.Expect(0, item.Length - first.Item.Length);
                }
            }
        }

        void NotPasted(Item item, TextKey why)
        {
            tally.Expect(1);
            tally.Failed(item.Path, Texts.Format(why, FilePath.Name(item.Path)), files: 1);
        }
    }

    /// <summary>Por qué no se puede llevar eso ahí. Null si se puede: de un celular se copia, pero no se quita nada, ni se lee mientras se escribe en él.</summary>
    private TextKey? Refusal(string path, string folder, bool move, bool whole) => devices.Of(path).Traits.MovesAcrossFolders ? null
        : whole ? TextKey.CannotMove
        : move ? TextKey.OnlyCopied
        : DevicePath.LineOf(path) is { } phone && Paths.Comparer.Equals(phone, DevicePath.LineOf(folder)) ? TextKey.SameDevice : null;

    /// <summary>Los nombres que tienen dos o más de los que se pegan.</summary>
    public static HashSet<string> Repeated(IEnumerable<string> sources) =>
        sources.GroupBy(p => Paths.Fold(FilePath.Name(p)), Paths.Comparer).Where(g => g.Skip(1).Any()).Select(g => g.Key).ToHashSet(Paths.Comparer);

    /// <summary>Lo que se quiere pegar y ya tiene allí a otro con su nombre, o lo tendrá: puede ser otro de los que se pegan.</summary>
    public async Task<IReadOnlyList<Clash>> ClashesAsync(IReadOnlyList<string> sources, string folder)
    {
        List<Clash> clashes = [];
        var there = await ThereAsync(folder).ConfigureAwait(false);
        var repeated = Repeated(sources);
        foreach (var path in sources.Where(p => !Paths.Comparer.Equals(FilePath.Parent(p), folder)))
        {
            var name = Paths.Fold(FilePath.Name(path));
            var isTaken = there.TryGetValue(name, out var other);
            if ((!isTaken && !repeated.Contains(name)) || await devices.Of(path).CheckAsync(path).ConfigureAwait(false) is not { } item)
            {
                continue;
            }

            if (isTaken)
            {
                clashes.Add(new Clash(ToEntry(item), ToEntry(other)));
            }
            else
            {
                there[name] = item;
            }
        }

        return clashes;

        static Entry ToEntry(Item i) => new(i.Path, i.IsFolder, i.Length, i.LastWriteUtc, i.IsHidden);
    }

    /// <summary>Lo que hay en una carpeta y lo que va a llegar, por nombre. Lanza si no existe ni va a existir, salvo que pueda faltar.</summary>
    private async Task<Dictionary<string, Item>> ThereAsync(string folder, bool canBeMissing = false)
    {
        var coming = await copies.InAsync(folder).ConfigureAwait(false);
        await devices.Of(folder).Edits.CreatedAsync(folder).ConfigureAwait(false);
        var items = await devices.Of(folder).ListAsync(folder).ConfigureAwait(false);
        if (items is null && !coming.IsComing && !canBeMissing)
        {
            throw Texts.Error(m => new DirectoryNotFoundException(m), TextKey.FolderGone, folder);
        }

        var there = new Dictionary<string, Item>(Paths.Comparer);
        foreach (var file in coming.Files.Where(f => f.IsLive))
        {
            there[NameOf(file.Path)] = new Item(file.Path, false, file.Length, default, false);
        }

        foreach (var sub in coming.Folders.Where(f => f.Pending > 0))
        {
            there[Paths.Fold(sub.Name)] = new Item(FilePath.Join(folder, sub.Name), true, 0, default, false);
        }

        foreach (var item in items ?? [])
        {
            there[NameOf(item.Path)] = item;
        }

        return there;

        static string NameOf(string path) => Paths.Fold(FilePath.Name(path));
    }
}
