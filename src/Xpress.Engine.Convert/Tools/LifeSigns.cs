using System.ComponentModel;
using System.Diagnostics;

namespace Xpress.Engine.Convert.Tools;

/// <summary>Si un proceso sigue vivo de verdad: cuenta lo que lleva o, si calla (al cerrar un fichero grande), al menos gasta procesador.</summary>
internal sealed class LifeSigns(Process process, ConvertOptions options)
{
    private long _seen = options.Time.GetTimestamp();
    private TimeSpan _worked;

    public void Seen() => Interlocked.Exchange(ref _seen, options.Time.GetTimestamp());

    public bool IsStalled()
    {
        if (Worked() is var worked && worked != _worked)
        {
            _worked = worked;
            Seen();
        }

        return options.Time.GetElapsedTime(Interlocked.Read(ref _seen)) >= options.StallTimeout;
    }

    private TimeSpan Worked()
    {
        try
        {
            return process.TotalProcessorTime;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { return _worked; }   // ya acabó: lo dirá él
    }
}
