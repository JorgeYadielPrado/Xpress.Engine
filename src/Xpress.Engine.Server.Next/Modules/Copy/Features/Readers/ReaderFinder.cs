using Xpress.Engine.Copy.Next;
using Xpress.Engine.Server.Next.Modules.Copy.Shared;
using Xpress.Engine.Server.Next.Shared;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.Readers;

/// <summary>Del id de un lector, como sale en la foto, a él. El id es el mismo aunque se cambie el disco del que lee.</summary>
internal sealed class ReaderFinder(CopyEngine engine, CopyErrors errors)
{
    public async Task<Result<CopyReader>> FindAsync(Guid id) =>
        (await engine.SnapshotAsync()).Readers.FirstOrDefault(r => r.Id == id) is { } reader ? engine.Reader(reader.Volume) : errors.ReaderNotFound;
}
