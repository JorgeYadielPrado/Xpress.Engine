using Xpress.Engine.Copy.Next;
using Old = Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Una fila, igual para los dos.</summary>
internal sealed record Row(string Path, bool IsFolder, long Length, string State, int Pending = 0, int Failed = 0);

/// <summary>Un destino y su explorador, en el motor viejo o en el nuevo: el mismo escenario corre en los dos.</summary>
internal interface IExplorerUnderTest : IAsyncDisposable
{
    void Pause();
    void Resume();

    /// <summary>Tira una carpeta y contesta cuando ya está en la cola.</summary>
    Task<Task> ThrowAsync(string path, int files);

    Task<IReadOnlyList<Row>> BrowseAsync(string folder = "");
    Task<(IReadOnlyList<Row> Rows, bool Truncated)> SearchAsync(string query, string folder = "", int limit = 500);

    Task<string> CreateFolderAsync(string folder, string name);
    Task<string> RenameAsync(string path, string name);

    /// <param name="open">La carpeta abierta: se queda aunque se vacíe. Null, se quitan las que queden vacías hasta la raíz.</param>
    Task<Deleted> DeleteAsync(string[] paths, string? open = null);

    /// <summary>Lo que la sesión tiene en el destino.</summary>
    Task<IReadOnlyList<string>> DeliveredAsync();

    /// <summary>Lo que quitaría tirar eso para quitarlo. Contesta el plan y cómo hacerlo.</summary>
    /// <param name="folder">La carpeta del destino en la que se suelta.</param>
    Task<(RemovalSeen Seen, Func<Task<Deleted>> Remove)> PlanRemovalAsync(string path, string folder = "");
}

/// <summary>Un plan de quitar, igual para los dos.</summary>
internal sealed record RemovalSeen(int Files, long Bytes, int Different, int Missing, int InWork, bool Refused = false);

/// <summary>Cómo acabó un borrado, igual para los dos.</summary>
internal sealed record Deleted(int Files, long Bytes, IReadOnlyList<string> Failed);

public sealed class Explorers : TheoryData<bool>
{
    public Explorers()
    {
        Add(false);
        Add(true);
    }

    internal static async Task<IExplorerUnderTest> CreateAsync(bool next, string root) => next ? await NextExplorer.CreateAsync(root) : new OldExplorer(root);
}

internal sealed class NextExplorer(CopyEngine engine, CopyTarget target, string root) : IExplorerUnderTest
{
    public static async Task<NextExplorer> CreateAsync(string root)
    {
        var engine = CopyEngine.Create();
        return new NextExplorer(engine, await engine.AddTargetAsync(root), root);
    }

    private readonly FileExplorer _explorer = TestDisk.Explorer(engine);

    public void Pause() => target.Pause();
    public void Resume() => target.Resume();

    public async Task<Task> ThrowAsync(string path, int files)
    {
        var job = engine.Copy([path], [target]);
        while (await target.WorkCountAsync() < files) await Task.Delay(10);
        return job.Completion;
    }

    public async Task<IReadOnlyList<Row>> BrowseAsync(string folder = "") => [.. (await _explorer.ListAsync(Path.Combine(root, folder))).Entries.Select(ToRow)];

    public async Task<(IReadOnlyList<Row>, bool)> SearchAsync(string query, string folder = "", int limit = 500)
    {
        var found = await _explorer.SearchAsync(query, Path.Combine(root, folder), new SearchOptions { Limit = limit });
        return ([.. found.Entries.Select(ToRow)], found.Truncated);
    }

    private Row ToRow(Entry e) => new(FilePath.Below(root, e.Path), e.IsFolder, e.Length, e.State.ToString(), e.Pending, e.Failed);

    public async Task<string> CreateFolderAsync(string folder, string name) => FilePath.Below(root, await _explorer.CreateFolderAsync(Path.Combine(root, folder), name));

    public async Task<string> RenameAsync(string path, string name) => FilePath.Below(root, await _explorer.RenameAsync(Path.Combine(root, path), name));

    public async Task<Deleted> DeleteAsync(string[] paths, string? open = null)
    {
        var options = new DeleteOptions { CleanUpTo = Path.Combine(root, open ?? "") };
        var done = await _explorer.Delete([.. paths.Select(p => Path.Combine(root, p))], options).Completion;
        return new Deleted(done.Files, done.Bytes, [.. done.Failed.Select(f => FilePath.Below(root, f.Path))]);
    }

    public Task<IReadOnlyList<string>> DeliveredAsync() => target.DeliveredAsync();

    public async Task<(RemovalSeen, Func<Task<Deleted>>)> PlanRemovalAsync(string path, string folder = "")
    {
        var plans = await _explorer.PlanRemovalAsync([path], [target], new CopyOptions { Structure = Structure.NoStructure.Within(folder) });
        var plan = Assert.Single(plans);
        return (new(plan.Files.Count, plan.Bytes, plan.Different.Count, plan.Missing, plan.InWork.Count, plan.Problem is not null), async () =>
        {
            var done = await _explorer.Remove(plans).Completion;
            return new Deleted(done.Files, done.Bytes, [.. done.Failed.Select(f => f.Path)]);
        });
    }

    public async ValueTask DisposeAsync()
    {
        await _explorer.DisposeAsync();
        await engine.DisposeAsync();
    }
}

internal sealed class OldExplorer : IExplorerUnderTest
{
    private readonly Old.CopyEngine _engine = Old.CopyEngine.Create();
    private readonly Old.Target _target;

    public OldExplorer(string root) => _target = _engine.AddTarget(root);

    public void Pause() => _target.Pause();
    public void Resume() => _target.Resume();

    public async Task<Task> ThrowAsync(string path, int files)
    {
        var job = _engine.Copy([path], [_target], new Old.CopyOptions { Structure = Old.Structure.KeepFolder });
        await job.WhenPlanned;
        return job.Completion;
    }

    public Task<IReadOnlyList<Row>> BrowseAsync(string folder = "") => Task.FromResult<IReadOnlyList<Row>>([.. _target.Explorer.Browse(folder).Entries.Select(ToRow)]);

    public Task<(IReadOnlyList<Row>, bool)> SearchAsync(string query, string folder = "", int limit = 500)
    {
        var found = _target.Explorer.Search(query, folder, limit);
        return Task.FromResult<(IReadOnlyList<Row>, bool)>(([.. found.Entries.Select(ToRow)], found.Truncated));
    }

    public Task<string> CreateFolderAsync(string folder, string name) => Task.Run(() => _target.Explorer.CreateFolder(folder, name));

    public Task<string> RenameAsync(string path, string name) => Task.Run(() => _target.Explorer.Rename(path, name));

    public Task<Deleted> DeleteAsync(string[] paths, string? open = null) => Task.Run(() =>
    {
        var done = _target.Explorer.Delete(paths, keep: open);
        return new Deleted(done.Files, done.Bytes, [.. done.Failed.Select(f => f.Path)]);
    });

    public Task<IReadOnlyList<string>> DeliveredAsync() => Task.FromResult<IReadOnlyList<string>>([.. _target.GetDelivered().Select(d => d.RelativePath)]);

    public async Task<(RemovalSeen, Func<Task<Deleted>>)> PlanRemovalAsync(string path, string folder = "")
    {
        var structure = folder.Length > 0 ? Old.Structure.Inside(folder) : Old.Structure.KeepFolder;
        var plan = Assert.Single(await Task.Run(() => _engine.PlanRemoval([path], [_target], new Old.CopyOptions { Structure = structure })));
        return (new(plan.Remove.Count, plan.RemoveBytes, plan.Different.Count, plan.Missing, plan.InWork.Count, plan.Refused is not null), async () =>
        {
            var done = await _target.Explorer.RemoveDroppedAsync(plan);
            return new Deleted(done.Files, done.Bytes, [.. done.Failed.Select(f => f.Path)]);
        });
    }

    private static Row ToRow(Old.BrowseEntry e) => new(e.Path, e.IsFolder, e.Length, e.State.ToString(), e.Pending, e.Failed);

    public ValueTask DisposeAsync() => _engine.DisposeAsync();
}
