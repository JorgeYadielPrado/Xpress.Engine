namespace Xpress.Engine.Explorer.Devices;

/// <summary>Lo que hay en un aparato, tal como lo dice él, con rutas completas. Cada clase de aparato, la suya: un disco, un celular…</summary>
internal interface IFileDevice
{
    /// <summary>Si está y se deja mirar.</summary>
    bool IsHere();

    /// <summary>Lo que tiene una carpeta, sin lo de dentro de las suyas. Null si no existe.</summary>
    IReadOnlyList<Item>? List(string folder);

    /// <summary>Todo lo que cuelga de una carpeta, según se va leyendo. No sigue los enlaces. Nada, si no existe.</summary>
    IEnumerable<Item> Walk(string folder);

    /// <summary>Null si no lo dice.</summary>
    Space? Space();
}

/// <summary>Un fichero o carpeta de un aparato.</summary>
internal readonly record struct Item(string Path, bool IsFolder, long Length, DateTime LastWriteUtc, bool IsHidden);
