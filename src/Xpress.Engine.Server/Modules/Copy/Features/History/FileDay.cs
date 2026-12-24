using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Features.History;

/// <summary>
/// Lo que le pasó a un fichero de un dispositivo en un día, en orden. Una entrega cuenta una vez aunque se anotara dos (un apagón);
/// si entre medias se borró, copiarlo otra vez sí es otra entrega.
/// </summary>
internal sealed class FileDay
{
    public FileDay(IReadOnlyList<HistoryEntry> entries)
    {
        var there = false;
        foreach (var entry in entries.Where(e => e.Event != HistoryEvent.Moved))
        {
            if (entry.Event == HistoryEvent.Copied && (entry.IsRecopy || !there))
            {
                Copies.Add(entry);
            }

            if (entry.Event != HistoryEvent.Failed)
            {
                there = entry.Event == HistoryEvent.Copied;
            }

            Last = entry;
        }
    }

    public List<HistoryEntry> Copies { get; } = [];

    /// <summary>Lo último que le pasó.</summary>
    public HistoryEntry Last { get; private set; } = null!;

    /// <summary>Si hay algo que contar: moverlo de sitio no lo es.</summary>
    public bool Counts => Last is not null;
}
