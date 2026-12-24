using Xpress.Engine.Copy;

namespace Xpress.Engine.Explorer.Copies;

/// <summary>
/// Pide permiso al motor antes de tocar algo. Lo que se está copiando o espera turno no se toca; mientras dura el permiso no se escribe
/// en ese destino, sin cortar ningún fichero; y al cerrarlo, sus cuentas dicen lo que hay. Fuera de los destinos no hace falta: contesta que sí.
/// </summary>
internal sealed class CopyGuard(CopyEngine engine)
{
    /// <param name="waitForOpen">Lo que se copia ahí ya se canceló: espera a que acabe de verdad en vez de negarse.</param>
    /// <exception cref="InvalidOperationException">Algo de ahí se copia, o es la carpeta de un destino.</exception>
    public async Task<CopyPermit> AskAsync(IReadOnlyList<string> paths, CancellationToken cancel, bool waitForOpen = false)
    {
        var permit = new CopyPermit();
        try
        {
            foreach (var target in (await engine.SnapshotAsync().ConfigureAwait(false)).Targets.Where(t => t.IsConnected))
            {
                if (paths.FirstOrDefault(p => FilePath.IsIn(p, target.Root)) is { } over)
                {
                    throw Texts.Error(m => new InvalidOperationException(m), TextKey.TargetInside, FilePath.Name(over));
                }

                List<string> inside = [.. paths.Where(p => FilePath.IsIn(target.Root, p)).Select(p => FilePath.Below(target.Root, p))];
                if (inside.Count > 0)
                {
                    permit.Add(target.Root, await StartAsync(engine.Target(target.Id), inside, waitForOpen, cancel).ConfigureAwait(false));
                }
            }
            return permit;
        }
        catch
        {
            await permit.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<TargetChange> StartAsync(CopyTarget target, List<string> paths, bool waitForOpen, CancellationToken cancel)
    {
        try
        {
            return await target.ChangeAsync(paths, waitForOpen, cancel).ConfigureAwait(false);
        }
        catch (InvalidOperationException e) when (e is not ObjectDisposedException) { throw new InvalidOperationException(engine.Describe(e), e); }
    }
}

/// <summary>El permiso, de todos los destinos a los que toca. Hay que cerrarlo siempre.</summary>
internal sealed class CopyPermit : IAsyncDisposable
{
    private readonly List<(string Root, TargetChange Change)> _changes = [];

    public void Add(string root, TargetChange change) => _changes.Add((root, change));

    /// <summary>Se cambió de nombre o de carpeta: lo que el motor entregó ahí sigue contando en su ruta nueva, si es del mismo destino.</summary>
    public void Renamed(string from, string to)
    {
        foreach (var (root, change) in _changes.Where(c => FilePath.IsIn(c.Root, from) && FilePath.IsIn(c.Root, to)))
        {
            change.Renamed(FilePath.Below(root, from), FilePath.Below(root, to));
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var (_, change) in _changes)
        {
            await change.DisposeAsync().ConfigureAwait(false);
        }
    }
}
