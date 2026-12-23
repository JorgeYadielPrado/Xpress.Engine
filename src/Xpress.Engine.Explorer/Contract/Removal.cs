using Xpress.Engine.Copy.Next;

namespace Xpress.Engine.Explorer;

/// <summary>
/// Quitar tirando, antes de hacerlo: con lo mismo que se tiraría, lo que se quitaría de un destino. Solo lo que es el mismo fichero (tamaño y fecha);
/// lo distinto se queda.
/// </summary>
/// <param name="Target">El destino.</param>
/// <param name="Root">Su raíz.</param>
/// <param name="Folder">La carpeta en la que cae la tirada: se queda aunque se vacíe.</param>
/// <param name="Files">Lo que se quita del disco.</param>
/// <param name="Different">Se llama igual pero es otro: se queda.</param>
/// <param name="Missing">Los que no están allí.</param>
/// <param name="InWork">Los que aún esperan, se copian o fallaron: salen de la lista de trabajo, y lo que se copia se cancela.</param>
/// <param name="Unread">Lo tirado que no se pudo mirar: de eso no se quita nada.</param>
/// <param name="Problem">Por qué no se puede quitar nada de ese destino. Null si se puede.</param>
internal sealed record RemovalPlan(TargetId Target, string Root, string Folder, IReadOnlyList<Entry> Files, IReadOnlyList<Entry> Different, int Missing,
    IReadOnlyList<PendingCopy> InWork, IReadOnlyList<ChangeFailure> Unread, string? Problem = null)
{
    /// <summary>Lo que se gana.</summary>
    public long Bytes => Files.Sum(f => f.Length);
}

/// <summary>Un fichero de la lista de trabajo de un destino.</summary>
internal sealed record PendingCopy(TransferId Id, string Path);
