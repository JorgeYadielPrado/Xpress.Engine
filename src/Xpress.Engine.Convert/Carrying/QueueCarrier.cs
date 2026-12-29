using Xpress.Engine.Convert.Drafts;
using Xpress.Engine.Convert.Jobs;
using Xpress.Engine.Convert.Saving;

namespace Xpress.Engine.Convert.Carrying;

/// <summary>
/// Lleva a otro equipo, en un fichero, la cola y lo que se prepara. Desde que se guarda se tiene al día: lo que se convierte sale de él, así que tras un apagón ya dice lo que
/// falta. Si otro equipo lo carga pasa a ser suyo, y este no lo vuelve a tocar.
/// </summary>
internal sealed class QueueCarrier : IAsyncDisposable
{
    private readonly JobQueue _queue;
    private readonly DraftList _drafts;
    private readonly SavedFile<Followed> _store;
    private readonly Lock _sync = new();
    private Followed _followed;
    private SavedFile<CarriedQueue> _file;

    public QueueCarrier(JobQueue queue, DraftList drafts, SavedFile<Followed> store)
    {
        (_queue, _drafts, _store, _followed) = (queue, drafts, store, store.Read());
        _file = Open(_followed);
        queue.Changed += Follow;
        drafts.Changed += FollowDrafts;
    }

    /// <summary>Guarda lo que no está convertido, también lo que falló, y lo que se prepara, y lo sigue.</summary>
    public async Task<(int Count, CarryProblem? Problem)> SaveAsync(string path)
    {
        var jobs = _queue.Jobs.Where(job => !IsOver(job)).ToList();
        var (profiles, drafts) = _drafts.Now;
        if (jobs.Count + drafts.Count == 0)
        {
            return (0, CarryProblem.NothingLeft);
        }

        var paths = new CarriedPaths(path);
        var packed = drafts.Select(draft => new FollowedDraft(true, paths.Pack(draft, profiles.Common)));
        return await KeepAsync(path, Pack(paths, jobs), [.. packed]).ConfigureAwait(false) ? (jobs.Count + drafts.Count, null) : (0, CarryProblem.QueueNotWritable);
    }

    /// <summary>Qué trae, sin tocar nada.</summary>
    public async Task<(CarriedLook? Look, CarryProblem? Problem)> LookAsync(string path, CancellationToken cancel)
    {
        var (queue, problem) = await CarriedReader.ReadAsync(path, cancel).ConfigureAwait(false);
        if (queue is null)
        {
            return (null, problem);
        }

        var paths = new CarriedPaths(path);
        var found = queue.Videos.ToLookup(video => paths.FindSource(video) is not null);
        var drafts = queue.Drafts.ToLookup(draft => paths.FindSource(draft) is not null);
        var profiles = _drafts.Now.Profiles.All;
        return (new CarriedLook(
            found[true].Count(),
            drafts[true].Count(),
            drafts[true].Count(draft => draft.Choice.Profile is { } name && !profiles.ContainsKey(name)),
            [.. found[false].Select(video => video.Request.Source).Concat(drafts[false].Select(draft => draft.Source)).Select(CarriedPaths.NameOf)],
            [.. found[true].Select(paths.MissingImage).OfType<string>().Distinct()],
            CanStay(paths, found[true])), null);
    }

    /// <summary>Añade a la cola lo que falta y a lo que se prepara lo suyo, y pasa a seguir el fichero. Lo ya convertido no se repite; lo que no se encuentra se queda en él.</summary>
    /// <param name="folder">Solo con <see cref="CarryPlace.Folder"/>.</param>
    public async Task<(CarriedLoad? Load, CarryProblem? Problem)> LoadAsync(string path, CarryPlace place, string? folder)
    {
        var (queue, problem) = await CarriedReader.ReadAsync(path, CancellationToken.None).ConfigureAwait(false);
        if (queue is null)
        {
            return (null, problem);
        }

        var paths = new CarriedPaths(path);
        var sources = queue.Videos.Select(video => (Video: video, Source: paths.FindSource(video))).ToLookup(one => one.Source is not null);
        if (place == CarryPlace.Same && !CanStay(paths, sources[true].Select(one => one.Video)))
        {
            return (null, CarryProblem.NoSamePlace);
        }

        var found = sources[true].Select(one => (one.Video.Under, Request: paths.Unpack(one.Video, one.Source!, place, folder))).ToList();
        var left = found.Where(one => one.Request.Overwrite || !File.Exists(one.Request.Output)).ToList();
        var added = _queue.Add(left.Select(one => one.Request));

        // Lo que ya estaba en esta cola es el mismo trabajo.
        var waiting = _queue.Jobs.Where(job => !IsOver(job)).ToLookup(job => job.Request.Output, job => job.Id, StringComparer.OrdinalIgnoreCase);
        var followed = left.Zip(added, (one, answer) => new FollowedVideo(
            answer.Id ?? (waiting[one.Request.Output] is var same && same.Any() ? same.First() : null), paths.Pack(one.Request, one.Under)));
        var missing = sources[false].Select(one => new FollowedVideo(null, one.Video)).ToList();
        var drafts = Prepare(paths, queue.Drafts);
        await KeepAsync(path, [.. followed, .. missing], drafts).ConfigureAwait(false);   // si no deja escribir, se convierte igual

        var refused = added.Count(one => one.Problem == ConvertProblem.OutputIsSource);
        var entered = added.Count(one => one.Id is not null);
        return (new CarriedLoad(entered, drafts.Count(one => one.IsHere), found.Count - entered - refused, missing.Count + drafts.Count(one => !one.IsHere), refused), null);
    }

    /// <summary>Los que están aquí se añaden a lo que se prepara. El que lleva un perfil que no hay, o el de todos, se queda con el de todos.</summary>
    private List<FollowedDraft> Prepare(CarriedPaths paths, IReadOnlyList<CarriedDraft> drafts)
    {
        var profiles = _drafts.Now.Profiles;
        var sources = drafts.Select(draft => (Draft: draft, Source: paths.FindSource(draft))).ToList();
        _drafts.Add(sources.Where(one => one.Source is not null).Select(one => CarriedPaths.Unpack(one.Draft, one.Source!)).Select(one =>
            one.Choice.Profile is { } name && name != profiles.Common && profiles.All.ContainsKey(name) ? one : (one.File, one.Choice with { Profile = null })));
        return [.. sources.Select(one => new FollowedDraft(one.Source is not null, one.Source is { } here ? one.Draft with { Source = here } : one.Draft))];
    }

    private static List<FollowedVideo> Pack(CarriedPaths paths, List<ConvertJob> jobs) =>
        [.. jobs.Zip(CarriedPaths.Under([.. jobs.Select(job => job.Request.Output)]), (job, under) => new FollowedVideo(job.Id, paths.Pack(job.Request, under)))];

    private static bool CanStay(CarriedPaths paths, IEnumerable<CarriedVideo> found) => found.Any() && found.All(paths.CanStay);

    /// <summary>Lo escribe con sello nuevo y desde ahí lo sigue.</summary>
    /// <returns>Si se pudo escribir.</returns>
    private async Task<bool> KeepAsync(string path, IReadOnlyList<FollowedVideo> videos, IReadOnlyList<FollowedDraft> drafts)
    {
        var next = new Followed(path, Guid.NewGuid(), videos, drafts);
        try
        {
            await SavedFile<CarriedQueue>.WriteAsync(path, next.Queue).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }

        lock (_sync)
        {
            _file = Open(next);
            Set(next);
        }

        // Lo que haya cambiado mientras se escribía.
        Follow(_queue.Jobs);
        FollowDrafts();
        return true;
    }

    /// <summary>
    /// Lo convertido y lo cancelado sale del fichero; lo que falló, y lo que solo se quitó de la lista, se queda. Lo que se preparaba y ya se mandó
    /// convertir entra como uno más.
    /// </summary>
    private void Follow(IReadOnlyList<ConvertJob> jobs)
    {
        lock (_sync)
        {
            var over = jobs.Where(IsOver).Select(job => job.Id).ToHashSet();
            var left = _followed.Videos.Where(one => one.Id is not { } id || !over.Contains(id)).ToList();
            left.AddRange(Sent(jobs));
            if (!left.SequenceEqual(_followed.Videos))
            {
                Set(_followed with { Videos = left });
                _file.Save(_followed.Queue);
            }
        }
    }

    /// <summary>Los trabajos nuevos de lo que se preparaba. Salen de lo que se prepara después, al quitarlos de allí.</summary>
    private List<FollowedVideo> Sent(IReadOnlyList<ConvertJob> jobs)
    {
        if (_followed.Drafts.Count == 0)
        {
            return [];
        }

        var drafts = _followed.Drafts.Where(one => one.IsHere).Select(one => one.Draft.Source).ToHashSet();
        var known = _followed.Videos.Select(one => one.Id).ToHashSet();
        var sent = jobs.Where(job => !IsOver(job) && !known.Contains(job.Id) && drafts.Contains(job.Request.Source)).ToList();
        return sent.Count == 0 ? [] : Pack(new CarriedPaths(_followed.Path), sent);
    }

    /// <summary>Lo que ya no se prepara sale del fichero, y lo elegido en los demás va como está ahora.</summary>
    private void FollowDrafts()
    {
        lock (_sync)
        {
            if (_followed.Drafts.Count == 0)
            {
                return;
            }

            var (profiles, now) = _drafts.Now;
            var choices = now.ToDictionary(draft => draft.Source, draft => draft.Choice with { Profile = draft.Choice.Profile ?? profiles.Common });
            var left = _followed.Drafts.Where(one => !one.IsHere || choices.ContainsKey(one.Draft.Source))
                .Select(one => one.IsHere ? one with { Draft = one.Draft with { Choice = choices[one.Draft.Source] } } : one).ToList();
            if (!left.SequenceEqual(_followed.Drafts))
            {
                Set(_followed with { Drafts = left });
                _file.Save(_followed.Queue);
            }
        }
    }

    private void Set(Followed next)
    {
        _followed = next;
        _store.Save(next);
    }

    private SavedFile<CarriedQueue> Open(Followed followed) => new(followed.Path, followed.Queue, () => IsMineAsync(followed));

    /// <summary>Si no está, su disco no está o se borró: no se crea otro. Si lo tiene otro equipo, se deja de seguir.</summary>
    private async Task<bool> IsMineAsync(Followed followed)
    {
        var (queue, _) = await CarriedReader.ReadAsync(followed.Path, CancellationToken.None).ConfigureAwait(false);
        if (queue is null || queue.Stamp == followed.Stamp)
        {
            return queue is not null;
        }

        lock (_sync)
        {
            if (_followed.Stamp == followed.Stamp)
            {
                Set(Followed.Nothing);
            }
        }

        return false;
    }

    private static bool IsOver(ConvertJob job) => job.State is JobState.Done or JobState.Cancelled;

    /// <summary>Después de cerrar la cola: hasta entonces puede cambiar.</summary>
    public async ValueTask DisposeAsync()
    {
        _queue.Changed -= Follow;
        _drafts.Changed -= FollowDrafts;
        await _file.FlushAsync().ConfigureAwait(false);
        await _store.FlushAsync().ConfigureAwait(false);
    }
}
