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
}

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

    private readonly FileExplorer _explorer = new(engine);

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
        var found = await _explorer.SearchAsync(query, Path.Combine(root, folder), limit);
        return ([.. found.Entries.Select(ToRow)], found.Truncated);
    }

    private Row ToRow(Entry e) => new(FilePath.Below(root, e.Path), e.IsFolder, e.Length, e.State.ToString(), e.Pending, e.Failed);

    public ValueTask DisposeAsync() => engine.DisposeAsync();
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

    private static Row ToRow(Old.BrowseEntry e) => new(e.Path, e.IsFolder, e.Length, e.State.ToString(), e.Pending, e.Failed);

    public ValueTask DisposeAsync() => _engine.DisposeAsync();
}
