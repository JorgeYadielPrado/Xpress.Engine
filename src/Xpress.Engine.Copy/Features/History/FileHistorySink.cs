using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Xpress.Engine.Copy.Platforms;

namespace Xpress.Engine.Copy.Features.History;

/// <summary>
/// El historial en un fichero por día, escrito aparte: la copia nunca lo espera. Cada línea llega al sistema en
/// cuanto se puede, y al dispositivo como mucho una vez por segundo (hacerlo con cada una frenaba trece veces la copia
/// de ficheros pequeños en el mismo disco): un apagón se lleva, como mucho, el último segundo del historial. Si su
/// disco falla, las líneas esperan y se vuelve a intentar.
/// </summary>
internal sealed class FileHistorySink : IHistorySink, IAsyncDisposable
{
    private static readonly TimeSpan _secureEvery = TimeSpan.FromSeconds(1);

    private readonly string _dir;
    private readonly IDiskFiles _disk;
    private readonly TimeProvider _time;
    private readonly Channel<HistoryEntry> _arriving = Channel.CreateUnbounded<HistoryEntry>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Queue<HistoryEntry> _waiting = new();
    private readonly Task _writing;
    private FileStream? _file;
    private DateOnly _day;

    public FileHistorySink(string dir, IDiskFiles disk, TimeProvider time)
    {
        _dir = dir;
        _disk = disk;
        _time = time;
        _writing = Task.Run(RunAsync);
    }

    public void Write(HistoryEntry entry) => _arriving.Writer.TryWrite(entry);

    private async Task RunAsync()
    {
        var pending = false;   // hay líneas sin asegurar en el dispositivo, o sin escribir
        var secured = _time.GetTimestamp();
        var more = _arriving.Reader.WaitToReadAsync().AsTask();
        while (true)
        {
            if (pending)
            {
                var left = _secureEvery - _time.GetElapsedTime(secured);
                if (left <= TimeSpan.Zero || await Task.WhenAny(more, Task.Delay(left, _time)).ConfigureAwait(false) != more)
                {
                    pending = !WriteAll(secure: true);
                    secured = _time.GetTimestamp();
                    continue;   // si el disco sigue fallando, se prueba otra vez aunque no llegue nada
                }
            }
            if (!await more.ConfigureAwait(false))
            {
                break;
            }

            while (_arriving.Reader.TryRead(out var entry))
            {
                _waiting.Enqueue(entry);
            }

            WriteAll(secure: false);
            pending = true;
            more = _arriving.Reader.WaitToReadAsync().AsTask();
        }
        WriteAll(secure: true);
        Close();
    }

    /// <summary>Escribe lo que espera. Contesta si quedó todo; si el disco falla, lo que falte se queda esperando.</summary>
    private bool WriteAll(bool secure)
    {
        try
        {
            while (_waiting.TryPeek(out var entry))
            {
                Open(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(entry.At, _time.LocalTimeZone).DateTime));
                _file!.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entry, DayHistory.Json) + "\n"));
                _file.Flush();
                _waiting.Dequeue();
            }
            if (secure && _file is not null)
            {
                _disk.Flush(_file.SafeFileHandle);
            }

            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
            Close();   // se vuelve a abrir en el próximo intento
            return false;
        }
    }

    private void Open(DateOnly day)
    {
        if (_file is not null && day == _day)
        {
            return;
        }

        if (_file is not null)
        {
            _disk.Flush(_file.SafeFileHandle);
        }

        Close();
        Directory.CreateDirectory(_dir);
        var path = DayHistory.PathOf(_dir, day);
        var clean = EndsClean(path);
        _file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read | FileShare.Delete);
        _day = day;
        if (!clean)
        {
            _file.Write("\n"u8);   // un corte dejó la última línea a medias: la nueva empieza en la suya
        }
    }

    private static bool EndsClean(string path)
    {
        if (!File.Exists(path))
        {
            return true;
        }

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length == 0)
        {
            return true;
        }

        file.Seek(-1, SeekOrigin.End);
        return file.ReadByte() == '\n';
    }

    private void Close()
    {
        try
        {
            _file?.Dispose();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning(e.Message); }
        _file = null;
    }

    public async ValueTask DisposeAsync()
    {
        _arriving.Writer.TryComplete();
        await _writing.ConfigureAwait(false);
    }
}
