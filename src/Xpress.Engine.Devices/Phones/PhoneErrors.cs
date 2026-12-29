namespace Xpress.Engine.Devices.Phones;

/// <summary>Los errores de un teléfono que no son del fichero.</summary>
internal static class PhoneErrors
{
    /// <summary>«Ocupado» de WPD (ERROR_BUSY, 0x800700AA): otro está usando el teléfono ahora.</summary>
    public static bool IsBusy(Exception e) => e.HResult == unchecked((int)0x800700AA) || e.InnerException is { } inner && IsBusy(inner);

    /// <summary>
    /// El teléfono dejó de atender aunque Windows aún lo enumere (se está desconectando o reconectando):
    /// ERROR_DEVICE_UNREACHABLE (0x80070141), ERROR_GEN_FAILURE (0x8007001F),
    /// ERROR_DEVICE_NOT_CONNECTED (0x8007048F) o ERROR_NOT_READY (0x80070015). No es un fallo del fichero.
    /// </summary>
    public static bool IsUnreachable(Exception e) => e.HResult is unchecked((int)0x80070141) or unchecked((int)0x8007001F)
        or unchecked((int)0x8007048F) or unchecked((int)0x80070015) || e.InnerException is { } inner && IsUnreachable(inner);
}
