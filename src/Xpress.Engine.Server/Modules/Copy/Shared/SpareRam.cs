using Xpress.Engine.Copy;
using Xpress.Engine.Server.Shared;

namespace Xpress.Engine.Server.Modules.Copy.Shared;

internal sealed class SpareRam(CopyEngine engine) : ISpareRam
{
    public async Task<bool> ReturnAsync()
    {
        var now = await engine.SnapshotAsync();
        if (now.Targets.Any(t => t.Running.Count > 0) || now.Readers.Any(r => r.Reading.Count > 0))
        {
            return false;
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);   // la única que la devuelve toda
        return true;
    }
}
