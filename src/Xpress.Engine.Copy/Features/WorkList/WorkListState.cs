namespace Xpress.Engine.Copy.Features.WorkList;

/// <summary>Una fila de la lista. Su sitio no cambia al copiarse ni al terminar: solo si el usuario la mueve.</summary>
internal sealed class WorkRow(TransferId id, string relative, long length, string? source)
{
    public TransferId Id { get; set; } = id;
    public string Relative { get; } = relative;
    public long Length { get; set; } = length;

    /// <summary>De dónde sale; null si llegó sin decirlo.</summary>
    public string? Source { get; } = source;

    public WorkState State { get; set; } = WorkState.Queued;
    public bool First { get; set; }
    public ReasonCode? Code { get; set; }
    public string? Detail { get; set; }

    /// <summary>La fila de lo ya entregado de esta misma ruta, que esta copia nueva sustituirá al terminar.</summary>
    public LinkedListNode<WorkRow>? Replaces { get; set; }

    public WorkItem ToItem() => new(State == WorkState.Done ? default : Id, Relative, Length, State, First, Code, Detail, Source);
}

/// <summary>
/// La lista de un destino en el orden en que se encoló (o en el que el usuario la movió). Busca por id y
/// por ruta sin recorrerla: pedirla con decenas de miles en cola cuesta lo que copiarla, nada más.
/// </summary>
internal sealed class TargetRows
{
    public LinkedList<WorkRow> Rows { get; } = new();

    /// <summary>Las filas con transferencia (en cola, copiándose o fallidas), por id.</summary>
    public Dictionary<TransferId, LinkedListNode<WorkRow>> ById { get; } = [];

    /// <summary>El usuario cambió el orden: hay que guardarlo.</summary>
    public bool IsReordered { get; set; }

    /// <summary>La fila más reciente de cada ruta.</summary>
    public Dictionary<string, LinkedListNode<WorkRow>> ByPath { get; } = new(Paths.Comparer);

    /// <summary>Lo de una carpeta: sus ficheros, y cuánto falta en cada una de las de dentro.</summary>
    public FolderWork In(string folder)
    {
        var prefix = folder.Length == 0 ? "" : folder + Path.DirectorySeparatorChar;
        List<WorkItem> files = [];
        var inside = new Dictionary<string, (int Pending, int Failed)>(Paths.Comparer);
        foreach (var (path, node) in ByPath)
        {
            if (!path.StartsWith(prefix, Paths.Comparison))
            {
                continue;
            }

            var cut = path.IndexOf(Path.DirectorySeparatorChar, prefix.Length);
            if (cut < 0)
            {
                files.Add(node.Value.ToItem());
                continue;
            }
            var (pending, failed) = node.Value.State switch
            {
                WorkState.Queued or WorkState.Copying => (1, 0),
                WorkState.Failed => (0, 1),
                _ => (0, 0),
            };
            if (pending + failed == 0)
            {
                continue;
            }

            var name = path[prefix.Length..cut];
            var sum = inside.GetValueOrDefault(name);
            inside[name] = (sum.Pending + pending, sum.Failed + failed);
        }
        return new FolderWork(files, [.. inside.Select(i => new SubfolderWork(i.Key, i.Value.Pending, i.Value.Failed))]);
    }

    public void Remove(LinkedListNode<WorkRow> node)
    {
        var row = node.Value;
        ById.Remove(row.Id);
        if (ByPath.TryGetValue(row.Relative, out var latest) && latest == node)
        {
            if (row.Replaces is { List: not null } before)
            {
                ByPath[row.Relative] = before;
            }
            else
            {
                ByPath.Remove(row.Relative);
            }
        }
        Rows.Remove(node);
    }
}
