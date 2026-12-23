using System.Collections.Concurrent;
using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

/// <summary>Las copias que se pidieron, por su id. Las terminadas se quedan: se puede preguntar cómo acabaron.</summary>
internal sealed class RunningCopies(CopyErrors errors)
{
    private readonly ConcurrentDictionary<long, CopyJob> _copies = [];

    public void Add(CopyJob copy) => _copies[copy.Id.Value] = copy;

    public Result<CopyJob> Find(long id) => _copies.TryGetValue(id, out var copy) ? copy : errors.CopyNotFound;
}
