namespace Xpress.Engine.Copy;

/// <summary>
/// Las rutas que alguien toca por fuera en un destino. Mientras las toca, de lo que haya en ellas no se puede decir
/// que ya está: se omitiría y se borraría justo después. Cuando acaba, se mira en el disco.
/// </summary>
internal sealed class TouchedPaths
{
    private readonly Dictionary<string, int> _now = new(Paths.Comparer);
    private readonly HashSet<string> _ever = new(Paths.Comparer);

    public void Begin(IEnumerable<string> items)
    {
        foreach (var item in items)
        {
            _now[item] = _now.GetValueOrDefault(item) + 1;
            _ever.Add(item);
        }
    }

    public void End(IEnumerable<string> items)
    {
        foreach (var item in items)
        {
            if (--_now[item] == 0)
            {
                _now.Remove(item);
            }
        }
    }

    /// <summary>Alguien la está tocando.</summary>
    public bool IsNow(string relative) => _now.Count > 0 && Paths.IsAt(_now.ContainsKey, relative);

    /// <summary>Alguien la tocó en la sesión: lo que se viera antes ahí hay que volver a mirarlo.</summary>
    public bool IsDoubtful(string relative) => _ever.Count > 0 && Paths.IsAt(_ever.Contains, relative);
}
