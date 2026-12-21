namespace Xpress.Engine.Copy.Next.Platforms.Unix;

/// <summary>Errores definitivos en macOS y Linux: .NET pone el errno en HResult, y estos valen lo mismo en los dos.</summary>
internal static class UnixErrors
{
    private const int Efbig = 27;
    private const int Enospc = 28;

    public static ReasonCode? Permanent(int errno) => errno switch
    {
        Enospc => ReasonCode.DiskFull,
        Efbig => ReasonCode.FileTooLarge,
        _ => null,
    };
}
