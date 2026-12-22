namespace Xpress.Engine.Copy.Next;

/// <summary>Un disco que ayuda a un lector: lee lo mismo de otra copia.</summary>
/// <param name="Folder">La carpeta de ese disco con lo mismo.</param>
internal sealed record ReaderHelper(string Volume, string Folder);

/// <summary>Un ayudante recién añadido.</summary>
/// <param name="Files">Cuántos de los ficheros que esperan tiene.</param>
internal sealed record HelperAdded(ReaderHelper Helper, int Files, long Bytes);

/// <summary>Lo que dio cambiar de disco de origen. Si falta algo en el nuevo, no se cambió nada.</summary>
/// <param name="FromFolder">La carpeta del disco de antes que se cambia por <paramref name="ToFolder"/>.</param>
/// <param name="Files">Cuántas copias se leerán ya del nuevo, contando cada fichero una vez por destino.</param>
/// <param name="Missing">Lo que no está igual en el nuevo, relativo a <paramref name="FromFolder"/>.</param>
internal sealed record SourceSwitch(string FromFolder, string ToFolder, int Files, long Bytes, IReadOnlyList<string> Missing)
{
    public bool Switched => Missing.Count == 0;
}

/// <summary>Una lectura en curso: qué disco lee y qué fichero.</summary>
internal sealed record ReadingFile(string Volume, string Path);

/// <summary>Lo que se lee de un disco de origen, en un instante.</summary>
/// <param name="Volume">El disco: con él se pide a <see cref="CopyEngine.Reader"/>.</param>
/// <param name="IsPaused">No empieza a leer nada nuevo de él.</param>
/// <param name="Parallel">Cuántos ficheros puede leer a la vez.</param>
/// <param name="Files">Lo que le falta, contando cada fichero una vez por destino.</param>
/// <param name="Reading">Lo que se lee ahora para él, de su disco y de los que le ayudan.</param>
/// <param name="IsAway">No está: lo suyo espera a que vuelva.</param>
internal sealed record ReaderSnapshot(string Volume, bool IsPaused, int Parallel, IReadOnlyList<ReaderHelper> Helpers, int Files, long Bytes, IReadOnlyList<ReadingFile> Reading, bool IsAway = false);
