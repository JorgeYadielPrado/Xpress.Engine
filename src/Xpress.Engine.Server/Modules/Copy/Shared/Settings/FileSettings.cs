using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Settings;

/// <param name="SharedChunk">Lo que se lee de una vez para todos los discos, en bytes.</param>
/// <param name="SmallFiles">Cómo se copian los pequeños.</param>
/// <param name="SmallFileLimit">Hasta cuántos bytes es pequeño.</param>
/// <param name="AutoRequeueNoRoom">Lo que no cabía entra solo cuando hay sitio.</param>
/// <param name="KeepNoRoom">Lo que no cabe espera en su lista. Si no, se descarta y <paramref name="AutoRequeueNoRoom"/> no cuenta.</param>
/// <param name="SkipIdentical">No copiar lo que ya está igual en el destino. Si no, se sobrescribe siempre.</param>
/// <param name="Conflicts">Otro fichero hacia una ruta que ya se copió en la sesión.</param>
/// <param name="Repeats">El mismo fichero hacia otra carpeta de un destino que ya lo tiene en la sesión.</param>
internal sealed record FileSettings(
    bool CopyEmptyFiles = false, int SharedChunk = 7 * 1024 * 1024, SmallFileCopy SmallFiles = SmallFileCopy.Direct, long SmallFileLimit = 1024 * 1024, bool AutoRequeueNoRoom = true, bool KeepNoRoom = true,
    bool SkipIdentical = true, PathConflicts Conflicts = PathConflicts.Replace, RepeatedFiles Repeats = RepeatedFiles.SkipAcrossDrops);
