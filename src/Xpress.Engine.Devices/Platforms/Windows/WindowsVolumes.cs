using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>El disco físico de un volumen: su bus (<c>STORAGE_BUS_TYPE</c>), si es extraíble, modelo y serie.</summary>
internal sealed record WindowsDisk(int Bus, bool IsRemovable, string? Model, string? Serial);

/// <summary>Lo que se pregunta a Windows sobre sus volúmenes, por letra (<c>E:\</c>) o por nombre interno (<c>\\?\Volume{…}\</c>). Sin WMI.</summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class WindowsVolumes
{
    private const int _nameSize = 64;   // «\\?\Volume{guid}\» son 49
    private const int _labelSize = 261;

    /// <summary>Los volúmenes fijos y extraíbles, tengan letra o no. Lo contesta el sistema sin preguntar a los discos.</summary>
    public static IReadOnlyList<WindowsVolume> All()
    {
        List<WindowsVolume> found = [];
        var name = stackalloc char[_nameSize];
        var search = FindFirstVolumeW(name, _nameSize);
        if (search == _invalidHandle)
        {
            return found;
        }

        try
        {
            do
            {
                var volume = new string(name);
                if (TypeOf(volume) is DriveType.Fixed or DriveType.Removable)
                {
                    found.Add(new WindowsVolume(volume, LetterOf(volume)));
                }
            }
            while (FindNextVolumeW(search, name, _nameSize) != 0);
        }
        finally { _ = FindVolumeClose(search); }
        return found;
    }

    public static DriveType TypeOf(string root) => (DriveType)GetDriveTypeW(root);

    private static string? LetterOf(string volume)
    {
        // Una lista de rutas acabadas en \0: la letra y las carpetas donde esté montado.
        var buffer = new char[1024];
        fixed (char* paths = buffer)
        {
            if (GetVolumePathNamesForVolumeNameW(volume, paths, buffer.Length, out _) == 0)
            {
                return null;
            }
        }

        return new string(buffer).Split('\0').FirstOrDefault(p => p.Length == 3 && p[1] == ':');
    }

    /// <summary>Tamaño, libre y sistema de ficheros (vacío en una carpeta de red). Null si no está listo.</summary>
    public static VolumeSize? Measure(string folder)
    {
        var root = Path.EndsInDirectorySeparator(folder) ? folder : folder + '\\';
        _ = SetThreadErrorMode(_failCriticalErrors, out var before);   // que no salga «inserte un disco»
        try
        {
            if (GetDiskFreeSpaceExW(root, out var free, out var total, out _) == 0)
            {
                return null;
            }

            var format = stackalloc char[_labelSize];
            var known = GetVolumeInformationW(root, null, 0, out var serial, out _, out _, format, _labelSize) != 0;
            return new VolumeSize(total, free, known ? new string(format) : "", known ? serial : 0);
        }
        finally { _ = SetThreadErrorMode(before, out _); }
    }

    public static (string? Label, string? Serial) Describe(string root)
    {
        var label = stackalloc char[_labelSize];
        if (GetVolumeInformationW(root, label, _labelSize, out var serial, out _, out _, null, 0) == 0)
        {
            return (null, null);
        }

        var text = new string(label);
        return (string.IsNullOrWhiteSpace(text) ? null : text, serial.ToString("X8"));
    }

    /// <summary>El nombre interno del volumen de una raíz, que es también lo que lo distingue de los demás.</summary>
    public static string? NameOf(string root)
    {
        var name = stackalloc char[_nameSize];
        return GetVolumeNameForVolumeMountPointW(root, name, _nameSize) != 0 ? new string(name) : null;
    }

    /// <summary>La carpeta de red de una letra (<c>\\nas\series</c>). Null si no se sabe. No pregunta al servidor.</summary>
    public static string? ShareOf(string root)
    {
        const int size = 1024;
        var name = stackalloc char[size];
        var length = size;
        return WNetGetConnectionW(root.TrimEnd('\\'), name, ref length) == 0 ? new string(name) : null;
    }

    /// <summary>La partición en que está (<see cref="PartitionRules"/>). Vacía si no contesta.</summary>
    public static ReadOnlySpan<byte> Partition(string root)
    {
        var buffer = new byte[256];
        return Ask(root, _ioctlDiskGetPartitionInfoEx, [], buffer) is var returned and > 0 ? buffer.AsSpan(0, returned) : [];
    }

    public static WindowsDisk? DiskOf(string root)
    {
        var buffer = new byte[1024];
        var returned = Ask(root, _ioctlStorageQueryProperty, new byte[12], buffer);   // STORAGE_PROPERTY_QUERY { StorageDeviceProperty, PropertyStandardQuery }
        if (returned < 36)
        {
            return null;
        }

        // STORAGE_DEVICE_DESCRIPTOR: RemovableMedia en 10; offsets de vendedor, producto y serie en 12, 16 y 24; BusType en 28.
        string? Text(int at)
        {
            var offset = BitConverter.ToInt32(buffer, at);
            if (offset <= 0 || offset >= returned)
            {
                return null;
            }

            var end = Array.IndexOf(buffer, (byte)0, offset);
            var text = Encoding.ASCII.GetString(buffer, offset, (end < 0 ? returned : end) - offset).Trim();
            return text.Length == 0 ? null : text;
        }
        var model = string.Join(' ', new[] { Text(12), Text(16) }.Where(s => s is not null));
        return new WindowsDisk(BitConverter.ToInt32(buffer, 28), buffer[10] != 0, model.Length == 0 ? null : model, Text(24));
    }

    // Abrir el volumen sin pedir acceso de lectura: basta para preguntar y no exige administrador.
    private static int Ask(string root, uint question, byte[] input, byte[] output)
    {
        var name = root.TrimEnd('\\');
        using var handle = CreateFileW(name.StartsWith(@"\\?\", StringComparison.Ordinal) ? name : @"\\.\" + name, 0, _fileShareReadWrite, 0, _openExisting, 0, 0);
        return !handle.IsInvalid && DeviceIoControl(handle, question, input, input.Length, output, output.Length, out var returned, 0) != 0 ? returned : 0;
    }

    private const nint _invalidHandle = -1;
    private const uint _failCriticalErrors = 1;
    private const uint _ioctlStorageQueryProperty = 0x002D1400;
    private const uint _ioctlDiskGetPartitionInfoEx = 0x00070048;
    private const uint _fileShareReadWrite = 0x1 | 0x2;
    private const uint _openExisting = 3;

    [LibraryImport("mpr.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int WNetGetConnectionW(string letter, char* share, ref int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint FindFirstVolumeW(char* name, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int FindNextVolumeW(nint search, char* name, int size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int FindVolumeClose(nint search);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetVolumePathNamesForVolumeNameW(string volume, char* paths, int size, out int needed);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetDriveTypeW(string root);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetDiskFreeSpaceExW(string folder, out long free, out long total, out long totalFree);

    [LibraryImport("kernel32.dll")]
    private static partial int SetThreadErrorMode(uint mode, out uint before);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetVolumeNameForVolumeMountPointW(string mountPoint, char* name, int size);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetVolumeInformationW(string root, char* label, int labelSize, out uint serial, out uint maxComponent, out uint flags, char* format, int formatSize);
}
