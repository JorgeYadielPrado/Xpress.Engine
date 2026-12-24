using System.Buffers.Binary;

namespace Xpress.Engine.Devices.Platforms;

/// <summary>
/// Si una partición sin letra es para guardar ficheros o es de Windows o del fabricante (arranque, recuperación). Puro: lee la respuesta de
/// <c>IOCTL_DISK_GET_PARTITION_INFO_EX</c>. Ante la duda, no lo es: ahí nunca se escribe.
/// </summary>
internal static class PartitionRules
{
    private const int _mbr = 0, _gpt = 1;
    private const ulong _requiredByPlatform = 1;                  // GPT_ATTRIBUTE_PLATFORM_REQUIRED
    private const long _systemReserved = 1L * 1024 * 1024 * 1024;  // la de arranque de un disco MBR mide de 100 a 500 MB

    // La de arranque (EFI), la reservada de Microsoft y la de recuperación.
    private static readonly HashSet<Guid> _systemTypes =
    [
        new("c12a7328-f81f-11d2-ba4b-00a0c93ec93b"), new("e3c9e316-0b5c-4db8-817d-f92df00215ae"), new(0xde94bba4, 0x06d1, 0x4d40, 0xa1, 0x6a, 0xbf, 0xd5, 0x01, 0x79, 0xd6, 0xac),
    ];

    // Del fabricante, de recuperación y de arranque EFI.
    private static readonly HashSet<byte> _systemKinds = [0x12, 0x27, 0xEF];

    // PARTITION_INFORMATION_EX: estilo en 0, tamaño en 16; en MBR, tipo en 32 y si arranca en 33; en GPT, tipo en 32 y atributos en 64.
    public static bool IsForFiles(ReadOnlySpan<byte> partition)
    {
        if (partition.Length < 72)
        {
            return false;
        }

        return BinaryPrimitives.ReadInt32LittleEndian(partition) switch
        {
            _gpt => !_systemTypes.Contains(new Guid(partition[32..48])) && (BinaryPrimitives.ReadUInt64LittleEndian(partition[64..]) & _requiredByPlatform) == 0,
            _mbr => !_systemKinds.Contains(partition[32]) && !(partition[33] != 0 && BinaryPrimitives.ReadInt64LittleEndian(partition[16..]) < _systemReserved),
            _ => false,
        };
    }
}
