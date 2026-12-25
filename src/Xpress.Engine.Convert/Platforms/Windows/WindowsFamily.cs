using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Xpress.Engine.Convert.Platforms.Windows;

/// <summary>
/// Los procesos que mueren con este, aunque a este lo maten: el sistema los cierra al desaparecer. Sin él, uno en pausa se quedaría congelado
/// para siempre con su fichero cogido.
/// </summary>
internal static partial class WindowsFamily
{
    private const int _extendedLimits = 9;
    private const uint _killOnClose = 0x2000;

    /// <summary>No se cierra nunca: lo hace el sistema con el proceso, y eso es lo que los mata.</summary>
    private static readonly Lazy<nint> _job = new(Create);

    /// <returns>Si queda atado. Si el sistema no deja, se convierte igual.</returns>
    public static bool Add(Process process) => _job.Value != 0 && AssignProcessToJobObject(_job.Value, process.Handle);

    private static nint Create()
    {
        var job = CreateJobObjectW(0, null);
        var limits = new ExtendedLimits { Flags = _killOnClose };
        return job != 0 && SetInformationJobObject(job, _extendedLimits, limits, (uint)Marshal.SizeOf<ExtendedLimits>()) ? job : 0;
    }

    /// <summary>JOBOBJECT_EXTENDED_LIMIT_INFORMATION: solo se usa lo que manda cerrarlos.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint LeastWorkingSet, MostWorkingSet;
        public uint MostProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong Reads, Writes, Others, ReadBytes, WrittenBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObjectW(nint security, string? name);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint job, int kind, in ExtendedLimits limits, uint length);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint job, nint process);
}
