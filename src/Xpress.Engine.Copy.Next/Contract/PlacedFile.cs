namespace Xpress.Engine.Copy.Next;

/// <summary>Un fichero del que ya se decidió dónde va (<see cref="CopyEngine.CopyFiles"/>).</summary>
/// <param name="Source">Su ruta completa.</param>
/// <param name="Path">Dónde queda en <paramref name="Target"/>, relativo a su raíz y con su nombre: puede ser otro.</param>
/// <param name="Length">Lo que medía al decidirlo. Si su disco se va antes de copiarlo, se espera a que vuelva.</param>
internal sealed record PlacedFile(string Source, CopyTarget Target, string Path, long Length, DateTime LastWriteUtc);
