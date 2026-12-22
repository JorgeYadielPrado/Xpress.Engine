namespace Xpress.Engine.Copy.Next;

/// <summary>
/// Qué se copia de una carpeta tirada. Un fichero tirado suelto se copia siempre: lo eligió quien lo tiró. Se cambia con
/// <see cref="EngineServices.Filter"/>.
/// </summary>
internal interface IFileFilter
{
    /// <summary>Si se entra en esa subcarpeta.</summary>
    bool IncludeFolder(string fullPath, FileAttributes attributes);

    /// <summary>Si se copia ese fichero.</summary>
    bool IncludeFile(string fullPath, FileAttributes attributes, long length);
}

/// <summary>
/// El de serie, como el motor viejo: se salta lo oculto y lo del sistema (<c>Thumbs.db</c>, <c>desktop.ini</c>,
/// <c>.DS_Store</c>, los <c>._nombre</c> de macOS…), ficheros y carpetas.
/// </summary>
internal sealed class HiddenAndSystemFilter : IFileFilter
{
    private const FileAttributes Skipped = FileAttributes.Hidden | FileAttributes.System;

    public bool IncludeFolder(string fullPath, FileAttributes attributes) => (attributes & Skipped) == 0;

    public bool IncludeFile(string fullPath, FileAttributes attributes, long length) => (attributes & Skipped) == 0;
}
