using System.Collections.Concurrent;
using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Shared;
using Xpress.Engine.Server.Next.Shared.Errors;

namespace Xpress.Engine.Server.Next.Features.Copies;

/// <summary>Las copias que se pidieron, por su id. Las terminadas se quedan: se puede preguntar cómo acabaron.</summary>
internal sealed class RunningCopies(ServerTexts texts)
{
    private readonly ConcurrentDictionary<long, CopyJob> _copies = [];

    public void Add(CopyJob copy) => _copies[copy.Id.Value] = copy;

    public Result<CopyJob> Find(long id) => _copies.TryGetValue(id, out var copy) ? copy : texts.Error(ErrorCode.CopyNotFound);
}
