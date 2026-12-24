using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Las copias que se pidieron, por su id. Las terminadas se quedan: se puede preguntar cómo acabaron.</summary>
internal sealed class RunningCopies(CopyErrors errors)
{
    private readonly ConcurrentDictionary<long, (CopyJob Copy, bool Moves)> _copies = [];

    /// <param name="moves">Quita el origen cuando sus destinos lo tienen.</param>
    public void Add(CopyJob copy, bool moves = false) => _copies[copy.Id.Value] = (copy, moves);

    public Result<CopyJob> Find(long id) => _copies.TryGetValue(id, out var found) ? found.Copy : errors.CopyNotFound;

    /// <summary>Lo que se le añada también se moverá.</summary>
    public bool Moves(long id) => _copies.TryGetValue(id, out var found) && found.Moves;
}
