using Xpress.Engine.Convert.Jobs;
using Xpress.Engine.Convert.Saving;

namespace Xpress.Engine.Convert.Carrying;

/// <summary>
/// Lleva la cola a otro equipo en un fichero. Desde que se guarda se tiene al día: lo que se convierte sale de él, así que tras un apagón ya dice lo que
/// falta. Si otro equipo lo carga pasa a ser suyo, y este no lo vuelve a tocar.
/// </summary>
internal sealed class QueueCarrier : IAsyncDisposable
{
    private readonly JobQueue _queue;
    private readonly SavedFile<Followed> _store;
    private readonly Lock _sync = new();
    private Followed _followed;
    private SavedFile<CarriedQueue> _file;

    public QueueCarrier(JobQueue queue, SavedFile<Followed> store)
    {
        (_queue, _store, _followed) = (queue, store, store.Read());
        _file = Open(_followed);
        queue.Changed += Follow;
    }

    /// <summary>Guarda lo que no está convertido, también lo que falló, y lo sigue.</summary>
    public async Task<(int Count, CarryProblem? Problem)> SaveAsync(string path)
    {
        var jobs = _queue.Jobs.Where(job => !IsOver(job)).ToList();
        if (jobs.Count == 0)
        {
            return (0, CarryProblem.NothingLeft);
        }

        var paths = new CarriedPaths(path);
        var videos = jobs.Zip(CarriedPaths.Under([.. jobs.Select(job => job.Request.Output)]), (job, under) => new FollowedVideo(job.Id, paths.Pack(job.Request, under)));
        return await KeepAsync(path, [.. videos]).ConfigureAwait(false) ? (jobs.Count, null) : (0, CarryProblem.QueueNotWritable);
    }

    /// <summary>Qué trae, sin tocar nada.</summary>
    public static async Task<(CarriedLook? Look, CarryProblem? Problem)> LookAsync(string path, CancellationToken cancel)
    {
        var (queue, problem) = await CarriedReader.ReadAsync(path, cancel).ConfigureAwait(false);
        if (queue is null)
        {
            return (null, problem);
        }

        var paths = new CarriedPaths(path);
        var found = queue.Videos.ToLookup(video => paths.FindSource(video) is not null);
        return (new CarriedLook(
            found[true].Count(),
            [.. found[false].Select(video => CarriedPaths.NameOf(video.Request.Source))],
            [.. found[true].Select(paths.MissingImage).OfType<string>().Distinct()],
            CanStay(paths, found[true])), null);
    }

    /// <summary>Añade a la cola lo que falta y pasa a seguir el fichero. Lo ya convertido no se repite; lo que no se encuentra se queda en él.</summary>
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
        await KeepAsync(path, [.. followed, .. missing]).ConfigureAwait(false);   // si no deja escribir, se convierte igual

        var refused = added.Count(one => one.Problem == ConvertProblem.OutputIsSource);
        var entered = added.Count(one => one.Id is not null);
        return (new CarriedLoad(entered, found.Count - entered - refused, missing.Count, refused), null);
    }

    private static bool CanStay(CarriedPaths paths, IEnumerable<CarriedVideo> found) => found.Any() && found.All(paths.CanStay);

    /// <summary>Lo escribe con sello nuevo y desde ahí lo sigue.</summary>
    /// <returns>Si se pudo escribir.</returns>
    private async Task<bool> KeepAsync(string path, IReadOnlyList<FollowedVideo> videos)
    {
        var next = new Followed(path, Guid.NewGuid(), videos);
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

        // Lo que haya acabado mientras se escribía.
        Follow(_queue.Jobs);
        return true;
    }

    /// <summary>Lo convertido y lo cancelado sale del fichero; lo que falló, y lo que solo se quitó de la lista, se queda.</summary>
    private void Follow(IReadOnlyList<ConvertJob> jobs)
    {
        lock (_sync)
        {
            if (_followed.Videos.Count == 0)
            {
                return;
            }

            var over = jobs.Where(IsOver).Select(job => job.Id).ToHashSet();
            var left = _followed.Videos.Where(one => one.Id is not { } id || !over.Contains(id)).ToList();
            if (left.Count < _followed.Videos.Count)
            {
                Set(_followed with { Videos = left });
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
        await _file.FlushAsync().ConfigureAwait(false);
        await _store.FlushAsync().ConfigureAwait(false);
    }
}
