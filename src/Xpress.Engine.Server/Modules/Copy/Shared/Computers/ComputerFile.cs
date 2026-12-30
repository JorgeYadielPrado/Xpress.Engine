using System.Globalization;
using Xpress.Engine.Copy;

namespace Xpress.Engine.Server.Modules.Copy.Shared.Computers;

/// <summary>
/// Un fichero de otro equipo que se está leyendo. Es una sola petición de principio a fin: cómo es viene con ella, y si cambia mientras,
/// el otro la corta. Si se corta, se sigue una vez por donde iba.
/// </summary>
internal sealed class ComputerFile : IDriverReading
{
    private readonly ComputerLink _link;
    private readonly string _name;
    private readonly Lock _sync = new();
    private HttpResponseMessage _answer;
    private Stream _content;
    private DriverFile _file;
    private long _at;
    private bool _closed;

    public ComputerFile(ComputerLink link, string name)
    {
        (_link, _name) = (link, name);
        (_answer, _content, _file) = Ask(0);
    }

    public DriverFile Look() => _file;

    public int Read(Memory<byte> into, long offset)
    {
        if (offset != _at)
        {
            Follow(offset);
        }

        int got;
        try
        {
            got = _content.Read(into.Span);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            Follow(offset);
            got = ComputerLink.Reached(() => _content.Read(into.Span));
        }

        _at += got;
        return got;
    }

    /// <summary>Otra petición, desde ahí. Si el fichero ya no es el mismo, lo dirá <see cref="Look"/>.</summary>
    private void Follow(long offset)
    {
        var (answer, content, file) = Ask(offset);
        lock (_sync)
        {
            _answer.Dispose();
            (_answer, _content, _file, _at) = (answer, content, file, offset);
            if (_closed)
            {
                answer.Dispose();
                throw new ReasonException(ReasonCode.TargetDisconnected);
            }
        }
    }

    private (HttpResponseMessage Answer, Stream Content, DriverFile File) Ask(long from)
    {
        var answer = _link.Read(_name, from);
        DateTime? date = answer.Headers.TryGetValues(GivenContent.LastWrite, out var said)
            && DateTime.TryParse(said.First(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when) ? when : null;
        return (answer, ComputerLink.Reached(() => answer.Content.ReadAsStream()), new DriverFile(from + (answer.Content.Headers.ContentLength ?? 0), date));
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _closed = true;
            _answer.Dispose();
        }
    }
}
