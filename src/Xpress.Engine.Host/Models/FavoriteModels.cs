using System.ComponentModel.DataAnnotations;

namespace Xpress.Engine.Host.Models;

/// <summary>
/// Un favorito. De origen (<c>source</c>): carpetas o ficheros que se copian a menudo; copiar nunca
/// borra, y cada destino recibe solo lo que le falta o cambió. De destino (<c>target</c>): un
/// dispositivo y, si se eligió, una carpeta suya.
/// </summary>
/// <param name="Id">Su identificador.</param>
/// <param name="Name">Nombre para enseñar (lo elige el usuario).</param>
/// <param name="Kind">De origen o de destino.</param>
/// <param name="Paths">De origen: las rutas que se copian.</param>
/// <param name="DeviceId">De destino: el identificador estable del dispositivo (<see cref="Device.Id"/>).</param>
/// <param name="Folder">De destino: la carpeta dentro del dispositivo, o null para el dispositivo entero.</param>
/// <param name="Available">Se puede usar ya: las rutas de origen existen, o el dispositivo está conectado.</param>
/// <param name="Missing">De origen: las rutas que ya no existen.</param>
/// <param name="TargetId">De destino: el destino activo de ese dispositivo, si lo está.</param>
/// <param name="LastUsed">La última vez que se copió con él (UTC).</param>
internal sealed record FavoriteView(
    string Id, string Name, [property: AllowedValues("source", "target")] string Kind, string[] Paths,
    string? DeviceId, string? Folder, bool Available, string[] Missing, int? TargetId, DateTime? LastUsed);

/// <summary>
/// Guardar un favorito. De origen: <paramref name="Paths"/>. De destino: <paramref name="TargetId"/> (el
/// destino activo cuyo dispositivo se guarda) o <paramref name="DeviceId"/>, y <paramref name="Folder"/>
/// si es una carpeta suya (relativa a su raíz).
/// </summary>
internal sealed record FavoriteRequest(
    [property: AllowedValues("source", "target")] string? Kind, string[]? Paths, int? TargetId, string? DeviceId,
    string? Folder, string? Name);

/// <summary>Renombrar un favorito o cambiarlo de sitio (<paramref name="Index"/>: su nueva posición).</summary>
internal sealed record FavoriteUpdate(string? Name, int? Index);

/// <summary>
/// Copiar con un favorito. De origen: a <paramref name="TargetIds"/> (sin ellos, a los destinos activos,
/// como al soltar). De destino: <paramref name="Paths"/> a ese dispositivo o carpeta.
/// </summary>
internal sealed record FavoriteCopyRequest(int[]? TargetIds, string[]? Paths);

/// <summary>Un destino de una tirada reciente.</summary>
/// <param name="DeviceId">El dispositivo (<see cref="Device.Id"/>), si se sabe.</param>
/// <param name="Name">Su nombre cuando se tiró.</param>
/// <param name="TargetId">El destino activo de ese dispositivo ahora, si lo está.</param>
internal sealed record RecentTargetView(string? DeviceId, string Name, int? TargetId);

/// <summary>Una tirada reciente, tal como se pidió.</summary>
/// <param name="Id">Su identificador.</param>
/// <param name="At">Cuándo (UTC).</param>
/// <param name="Name">Lo tirado, para enseñarlo (el nombre de lo único tirado, o cuántas cosas).</param>
/// <param name="Paths">Las rutas tiradas.</param>
/// <param name="Targets">A qué dispositivos.</param>
/// <param name="Mode">copy, differences, mirror o sync.</param>
/// <param name="OnlyFiles">Con «solo ficheros».</param>
/// <param name="Folder">Soltado en esa carpeta del explorador.</param>
/// <param name="Explorer">Soltado en el explorador.</param>
/// <param name="Moved">Fue mover: el origen ya no está, no se puede repetir.</param>
/// <param name="Available">Las rutas siguen ahí.</param>
internal sealed record RecentView(
    string Id, DateTime At, string Name, string[] Paths, RecentTargetView[] Targets,
    [property: AllowedValues("copy", "differences", "mirror", "sync")] string Mode,
    bool OnlyFiles, string? Folder, bool Explorer, bool Moved, bool Available);
