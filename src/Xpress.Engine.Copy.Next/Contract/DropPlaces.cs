namespace Xpress.Engine.Copy.Next;

/// <summary>Dónde quedaría cada fichero de una tirada en un destino (<see cref="DropPreview.PlacesAsync"/>).</summary>
/// <param name="Root">La raíz del destino. Null si no está conectado: entonces no hay ficheros.</param>
/// <param name="Folder">La carpeta del destino en la que cae la tirada, «» si es la raíz. Esa no es de la tirada: las de dentro, sí.</param>
/// <param name="Files">También los que ya están allí iguales y los que la tirada omitiría.</param>
/// <param name="Unread">Lo tirado que no se pudo mirar: ruta y razón.</param>
internal sealed record DropPlaces(CopyTarget Target, string? Root, string Folder, IReadOnlyList<PlacedFile> Files, IReadOnlyList<(string Path, string Reason)> Unread);
