namespace Xpress.Engine.Observer;

/// <summary>Los cambios que esperan a contarse, en el orden en que pasaron. Lo que le pasa muchas veces a lo mismo sale una.</summary>
internal sealed class Gathered(int most)
{
    private readonly List<Change> _changes = [];
    private readonly Dictionary<(string Root, string Path), int> _last = [];
    private readonly HashSet<string> _lost = [];

    public bool IsEmpty => _changes.Count == 0 && _lost.Count == 0;

    public void Add(Change change)
    {
        if (_lost.Contains(change.Root))
        {
            return;   // ya no se sabe nada de ahí: uno más no dice nada
        }

        if (change.Kind == ChangeKind.Lost || _changes.Count >= most)
        {
            Lose(change.Root);
            return;
        }
        if (change.Kind == ChangeKind.Renamed)
        {
            _last.Clear();   // desde aquí las rutas son otras: lo de antes no se toca
        }
        else if (_last.TryGetValue((change.Root, change.Path), out var at))
        {
            // Aparecer y seguir creciendo es aparecer. En lo demás manda lo último.
            if (_changes[at].Kind != ChangeKind.Appeared || change.Kind != ChangeKind.Changed)
            {
                _changes[at] = change;
            }

            return;
        }
        _last[(change.Root, change.Path)] = _changes.Count;
        _changes.Add(change);
    }

    private void Lose(string root)
    {
        _lost.Add(root);
        _changes.RemoveAll(c => c.Root == root);
        _last.Clear();
    }

    /// <summary>Todo lo que hay, y empieza de cero.</summary>
    public IReadOnlyList<Change> Take()
    {
        List<Change> all = [.. _lost.Select(root => new Change(root, ChangeKind.Lost, root)), .. _changes];
        _changes.Clear();
        _last.Clear();
        _lost.Clear();
        return all;
    }
}
