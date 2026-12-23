using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Server.Next.Modules.Copy.Shared.Settings;

/// <param name="SharedChunk">Lo que se lee de una vez para todos los discos, en bytes.</param>
/// <param name="SmallFiles">Cómo se copian los pequeños.</param>
/// <param name="SmallFileLimit">Hasta cuántos bytes es pequeño.</param>
/// <param name="AutoRequeueNoRoom">Lo que no cabía entra solo cuando hay sitio.</param>
internal sealed record FileSettings(
    bool CopyEmptyFiles = false, int SharedChunk = 7 * 1024 * 1024, SmallFileCopy SmallFiles = SmallFileCopy.Direct, long SmallFileLimit = 1024 * 1024, bool AutoRequeueNoRoom = true);
