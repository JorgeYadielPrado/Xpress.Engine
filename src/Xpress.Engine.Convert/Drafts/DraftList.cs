using System.Text.Json;
using Xpress.Engine.Convert.Media;
using Xpress.Engine.Convert.Saving;

namespace Xpress.Engine.Convert.Drafts;

/// <summary>Lo que se guarda para la próxima vez.</summary>
internal sealed record SavedDrafts(DraftProfiles Profiles, IReadOnlyList<Draft> Drafts)
{
    public static SavedDrafts Empty { get; } = new(new DraftProfiles(null, new Dictionary<string, DraftProfile>()), []);
}

/// <summary>Mirar un fichero, tal como estaba al pedirlo.</summary>
/// <param name="Turn">Si al acabar ya se pidió otra cosa, lo mirado no vale.</param>
internal sealed record Asked(string Source, int Turn, ConvertRequest Request);

/// <summary>
/// Lo que se prepara para convertir, en su orden. Añadir, cambiar y quitar vuelven al momento: lo que haya que mirar se deja pedido
/// y otro lo mira (<see cref="DraftReader"/>).
/// </summary>
internal sealed class DraftList
{
    private static readonly DraftProfile _default = new(new ConvertProfile());

    private readonly SavedFile<SavedDrafts> _store;
    private readonly Action<string> _ask;
    private readonly Lock _sync = new();
    private readonly OrderedDictionary<string, Entry> _drafts = [];
    private readonly List<DraftWatch> _watches = [];
    private DraftProfiles _profiles;
    private int _unread;

    public DraftList(SavedFile<SavedDrafts> store, Action<string> ask)
    {
        (_store, _ask) = (store, ask);
        var saved = store.Read();
        _profiles = saved.Profiles;
        foreach (var draft in saved.Drafts)
        {
            _drafts[draft.Source] = new Entry(draft);
            if (draft.State == DraftState.Reading)
            {
                _unread++;
                ask(draft.Source);
            }
        }
    }

    /// <summary>Se pidió algo que la cambia. Se avisa ya sin el candado: quien escucha pregunta cómo queda.</summary>
    public event Action? Changed;

    /// <summary>Cómo está ahora.</summary>
    public SavedDrafts Now
    {
        get
        {
            lock (_sync)
            {
                return new SavedDrafts(_profiles, [.. _drafts.Values.Select(entry => entry.Now)]);
            }
        }
    }

    private sealed class Entry(Draft now)
    {
        public Draft Now { get; set; } = now;

        public int Turn { get; set; }

        /// <summary>Ya lo está mirando alguien.</summary>
        public bool IsTaken { get; set; }
    }

    /// <summary>Al final, por este orden. El que ya estaba se queda como estaba.</summary>
    public void Add(IEnumerable<(FoundFile File, DraftChoice Choice)> files) => Change(() =>
    {
        foreach (var (file, choice) in files)
        {
            var draft = new Draft(file.Path, file.Relative, file.Length, choice, DraftState.Reading, IsReady: false, null);
            if (_drafts.TryAdd(file.Path, new Entry(draft)))
            {
                _unread++;
                Look(_drafts[file.Path]);
            }
        }
    });

    /// <summary>Cambia lo elegido de unos. Los que ya no están no cuentan.</summary>
    public void Choose(IReadOnlyDictionary<string, DraftChoice> choices) => Change(() =>
    {
        foreach (var (source, choice) in choices)
        {
            if (_drafts.TryGetValue(source, out var entry))
            {
                entry.Now = entry.Now with { Choice = choice };
                LookAgain(entry);
            }
        }
    });

    public void Remove(IEnumerable<string> sources) => Change(() =>
    {
        foreach (var source in sources)
        {
            if (!_drafts.Remove(source, out var entry))
            {
                continue;
            }

            _unread -= entry.Now.State == DraftState.Reading ? 1 : 0;
            foreach (var watch in _watches)
            {
                watch.Changed.Remove(source);
                watch.Gone.Add(source);
            }
        }
    });

    /// <summary>Solo se vuelven a mirar los que con esto salen de otra manera.</summary>
    public void Use(DraftProfiles profiles) => Change(() =>
    {
        var before = _profiles;
        _profiles = profiles;
        foreach (var entry in _drafts.Values.Where(entry => !AreSame(ProfileOf(entry.Now, before), ProfileOf(entry.Now, profiles))))
        {
            LookAgain(entry);
        }
    });

    /// <summary>El que toca mirar; null si ya no hace falta.</summary>
    public Asked? Take(string source)
    {
        lock (_sync)
        {
            if (!_drafts.TryGetValue(source, out var entry) || entry.IsTaken || entry.Now.State != DraftState.Reading)
            {
                return null;
            }

            entry.IsTaken = true;
            var choice = entry.Now.Choice;
            return new Asked(source, entry.Turn, new ConvertRequest(source, "", ProfileOf(entry.Now, _profiles).Profile, choice.AudioTracks, choice.SubtitleTracks));
        }
    }

    /// <summary>Lo que se vio. Al mirar el último se guarda: con cada uno sería escribir la lista entera cientos de veces.</summary>
    public void Put(Asked asked, Analysis analysis)
    {
        lock (_sync)
        {
            if (!_drafts.TryGetValue(asked.Source, out var entry) || entry.Turn != asked.Turn || !entry.IsTaken)
            {
                return;
            }

            var state = Worth.Of(analysis, ProfileOf(entry.Now, _profiles), entry.Now.Choice.IsForced);
            entry.IsTaken = false;
            entry.Now = entry.Now with { State = state, IsReady = state == DraftState.Good, Analysis = analysis };
            Mark(entry);
            Tell();
            if (--_unread == 0)
            {
                Save();
            }
        }
    }

    /// <summary>Quien quiere saber lo que cambia. Lo primero que se le cuenta es la lista entera.</summary>
    public DraftWatch Watch()
    {
        var watch = new DraftWatch(this);
        lock (_sync)
        {
            _watches.Add(watch);
        }

        watch.Tell();
        return watch;
    }

    public void Forget(DraftWatch watch)
    {
        lock (_sync)
        {
            _watches.Remove(watch);
        }
    }

    public DraftNews TakeNews(DraftWatch watch)
    {
        lock (_sync)
        {
            var drafts = _drafts.Values.Where(entry => watch.IsAll || watch.Changed.Contains(entry.Now.Source)).Select(entry => entry.Now).ToList();
            var news = new DraftNews(watch.IsAll, _profiles.Common, drafts, watch.IsAll ? [] : [.. watch.Gone]);
            watch.IsAll = false;
            watch.Changed.Clear();
            watch.Gone.Clear();
            return news;
        }
    }

    private void LookAgain(Entry entry)
    {
        _unread += entry.Now.State == DraftState.Reading ? 0 : 1;
        entry.Turn++;
        entry.IsTaken = false;
        Look(entry);
    }

    private void Look(Entry entry)
    {
        entry.Now = entry.Now with { State = DraftState.Reading, IsReady = entry.Now.Choice.IsForced || !Worth.HasLimits(ProfileOf(entry.Now, _profiles)) };
        Mark(entry);
        _ask(entry.Now.Source);
    }

    private static DraftProfile ProfileOf(Draft draft, DraftProfiles profiles) =>
        Named(draft.Choice.Profile, profiles) ?? Named(profiles.Common, profiles) ?? _default;

    private static DraftProfile? Named(string? name, DraftProfiles profiles) => name is null ? null : profiles.All.GetValueOrDefault(name);

    /// <summary>Por lo que dicen: dentro llevan listas, que no se comparan solas.</summary>
    private static bool AreSame(DraftProfile one, DraftProfile other) => one == other || JsonSerializer.Serialize(one) == JsonSerializer.Serialize(other);

    /// <summary>Todo lo que se pide pasa por aquí: se cambia, se guarda y se cuenta.</summary>
    private void Change(Action change)
    {
        lock (_sync)
        {
            change();
            Save();
            Tell();
        }

        Changed?.Invoke();
    }

    private void Save() => _store.Save(Now);

    private void Mark(Entry entry) => _watches.ForEach(watch => watch.Changed.Add(entry.Now.Source));

    private void Tell() => _watches.ForEach(watch => watch.Tell());
}
