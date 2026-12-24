using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Tests;

/// <summary>Una fila, con su ruta dentro del destino.</summary>
internal sealed record Row(string Path, bool IsFolder, long Length, string State, int Pending = 0, int Failed = 0);

/// <summary>Un plan de quitar.</summary>
internal sealed record RemovalSeen(int Files, long Bytes, int Different, int Missing, int InWork, bool Refused = false);

/// <summary>Cómo acabó un borrado.</summary>
internal sealed record Deleted(int Files, long Bytes, IReadOnlyList<string> Failed);

/// <summary>Un destino y su explorador, con rutas dentro de él: lo que usan los escenarios.</summary>
internal sealed class ExplorerUnderTest(CopyEngine engine, CopyTarget target, string root) : IAsyncDisposable
{
    public static async Task<ExplorerUnderTest> CreateAsync(string root)
    {
        var engine = CopyEngine.Create();
        return new ExplorerUnderTest(engine, await engine.AddTargetAsync(root), root);
    }

    private readonly FileExplorer _explorer = TestDisk.Explorer(engine);

    public void Pause() => target.Pause();
    public void Resume() => target.Resume();

    /// <summary>Tira una carpeta y contesta cuando ya está en la cola.</summary>
    public async Task<Task> ThrowAsync(string path, int files)
    {
        var job = engine.Copy([path], [target]);
        while (await target.WorkCountAsync() < files)
        {
            await Task.Delay(10);
        }

        return job.Completion;
    }

    public async Task<IReadOnlyList<Row>> BrowseAsync(string folder = "") => [.. (await _explorer.ListAsync(Path.Combine(root, folder))).Entries.Select(ToRow)];

    public async Task<(IReadOnlyList<Row> Rows, bool Truncated)> SearchAsync(string query, string folder = "", int limit = 500)
    {
        var found = await _explorer.SearchAsync(query, Path.Combine(root, folder), new SearchOptions { Limit = limit });
        return ([.. found.Entries.Select(ToRow)], found.Truncated);
    }

    private Row ToRow(Entry e) => new(FilePath.Below(root, e.Path), e.IsFolder, e.Length, e.State.ToString(), e.Pending, e.Failed);

    public async Task<string> CreateFolderAsync(string folder, string name) => FilePath.Below(root, await _explorer.CreateFolderAsync(Path.Combine(root, folder), name));

    public async Task<string> RenameAsync(string path, string name) => FilePath.Below(root, await _explorer.RenameAsync(Path.Combine(root, path), name));

    /// <param name="open">La carpeta abierta: se queda aunque se vacíe. Null, se quitan las que queden vacías hasta la raíz.</param>
    public async Task<Deleted> DeleteAsync(string[] paths, string? open = null)
    {
        var options = new DeleteOptions { CleanUpTo = Path.Combine(root, open ?? "") };
        var done = await _explorer.Delete([.. paths.Select(p => Path.Combine(root, p))], options).Completion;
        return new Deleted(done.Files, done.Bytes, [.. done.Failed.Select(f => FilePath.Below(root, f.Path))]);
    }

    /// <summary>Lo que la sesión tiene en el destino.</summary>
    public Task<IReadOnlyList<string>> DeliveredAsync() => target.DeliveredAsync();

    /// <summary>Lo que quitaría tirar eso para quitarlo. Contesta el plan y cómo hacerlo.</summary>
    /// <param name="folder">La carpeta del destino en la que se suelta.</param>
    public async Task<(RemovalSeen Seen, Func<Task<Deleted>> Remove)> PlanRemovalAsync(string path, string folder = "")
    {
        var plans = await _explorer.PlanRemovalAsync([path], [target], new CopyOptions { Structure = Structure.NoStructure.Within(folder) });
        var plan = Assert.Single(plans);
        return (new(plan.Files.Count, plan.Bytes, plan.Different.Count, plan.Missing, plan.InWork.Count, plan.Problem is not null), async () =>
        {
            var done = await _explorer.Remove(plans).Completion;
            return new Deleted(done.Files, done.Bytes, [.. done.Failed.Select(f => f.Path)]);
        }
        );
    }

    public async ValueTask DisposeAsync()
    {
        await _explorer.DisposeAsync();
        await engine.DisposeAsync();
    }
}
