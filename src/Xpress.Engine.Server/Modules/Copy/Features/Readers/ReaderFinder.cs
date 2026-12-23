using Xpress.Engine.Copy;
using Xpress.Engine.Server.Modules.Copy.Shared;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Features.Readers;

/// <summary>Del id de un lector, como sale en la foto, a él. El id es el mismo aunque se cambie el disco del que lee.</summary>
internal sealed class ReaderFinder(CopyEngine engine, CopyErrors errors)
{
    public async Task<Result<CopyReader>> FindAsync(Guid id) =>
        (await engine.SnapshotAsync()).Readers.FirstOrDefault(r => r.Id == id) is { } reader ? engine.Reader(reader.Volume) : errors.ReaderNotFound;
}
