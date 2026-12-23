using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer.Devices;

/// <summary>Lo que hay en un aparato, tal como lo dice él, con rutas completas. Cada clase de aparato, la suya: un disco, un celular…</summary>
internal interface IFileDevice
{
    DeviceTraits Traits => new();

    /// <summary>Si está y se deja mirar.</summary>
    bool IsHere();

    /// <summary>Lo que tiene una carpeta, sin lo de dentro de las suyas. Null si no existe.</summary>
    IReadOnlyList<Item>? List(string folder);

    /// <summary>
    /// Lo mismo para enseñarlo: un aparato que hace una sola cosa a la vez no se queda esperando a poder, dice lo último que vio o que está ocupado.
    /// </summary>
    Glimpse Glance(string folder) => new(List(folder));

    /// <summary>Lo que hay en esa ruta. Null si nada. De un enlace, el enlace.</summary>
    Item? Look(string path);

    /// <summary>Lo que tiene dentro un fichero, para leerlo de principio a fin.</summary>
    Stream Open(string path);

    /// <summary>Null si no lo dice.</summary>
    Space? Space();

    /// <summary>Con qué se cambia.</summary>
    IFileEditor Editor { get; }
}

/// <summary>
/// Cambiar lo que hay en un aparato, una cosa cada vez. Nunca pisa lo que ya está sin que se le pida. Lo que no se puede, lanza: <see cref="UnauthorizedAccessException"/> si no se arregla
/// esperando, <see cref="IOException"/> si puede que sí (otro programa lo tiene cogido).
/// </summary>
internal interface IFileEditor
{
    /// <summary>Cuánto merece la pena insistir con algo que otro tiene cogido.</summary>
    TimeSpan HeldFor { get; }

    void CreateFolder(string path);

    /// <summary>Cambia de nombre o de carpeta, dentro del aparato.</summary>
    /// <param name="replace">Si allí hay otro fichero, lo sustituye. Sin esto, falla.</param>
    void Move(Item from, string to, bool replace);

    /// <summary>Borra un fichero, un enlace (sin tocar a dónde lleva) o una carpeta vacía. Que ya no esté no es un fallo.</summary>
    void Delete(Item item);
}

/// <summary>Un fichero o carpeta de un aparato.</summary>
/// <param name="IsFolder">También un enlace a una carpeta.</param>
internal readonly record struct Item(string Path, bool IsFolder, long Length, DateTime LastWriteUtc, bool IsHidden, bool IsLink = false)
{
    /// <summary>Una carpeta que se acaba de crear.</summary>
    public static Item NewFolder(string path) => new(path, true, 0, TimeProvider.System.GetUtcNow().UtcDateTime, IsHidden: Paths.IsHiddenByName(path));
}
