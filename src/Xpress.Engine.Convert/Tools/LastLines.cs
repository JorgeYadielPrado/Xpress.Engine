namespace Xpress.Engine.Convert.Tools;

/// <summary>Las últimas líneas de lo que alguien va escribiendo: con un vídeo roto se queja miles de veces.</summary>
internal sealed class LastLines
{
    private const int _most = 12;

    private readonly Queue<string> _lines = new();

    /// <summary>Se lee cuando ya no se escribe más, o desde quien cierra el proceso.</summary>
    public string Text
    {
        get
        {
            lock (_lines)
            {
                return string.Join('\n', _lines);
            }
        }
    }

    public void Add(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        lock (_lines)
        {
            _lines.Enqueue(line.Trim());
            if (_lines.Count > _most)
            {
                _lines.Dequeue();
            }
        }
    }
}
