namespace Xpress.Engine.Copy.Platforms.Unix;

/// <summary>Errores definitivos en macOS y Linux: .NET pone el errno en HResult, y estos valen lo mismo en los dos.</summary>
internal static class UnixErrors
{
    private const int _efbig = 27;
    private const int _enospc = 28;

    public static ReasonCode? Permanent(int errno) => errno switch
    {
        _enospc => ReasonCode.DiskFull,
        _efbig => ReasonCode.FileTooLarge,
        _ => null,
    };
}
