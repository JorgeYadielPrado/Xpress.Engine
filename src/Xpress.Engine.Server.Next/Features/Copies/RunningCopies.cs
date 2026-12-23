using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Features.Copies;

/// <summary>Las copias que se pidieron, por su id. Las terminadas se quedan: se puede preguntar cómo acabaron.</summary>
internal sealed class RunningCopies
{
    private readonly ConcurrentDictionary<long, CopyJob> _copies = [];

    public void Add(CopyJob copy) => _copies[copy.Id.Value] = copy;

    public CopyJob Find(long id) => _copies.GetValueOrDefault(id) ?? throw new NotFoundException(ErrorCode.CopyNotFound);
}
