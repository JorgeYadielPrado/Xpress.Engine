using Xpress.Engine.Copy;

namespace Xpress.Engine.Devices;

/// <summary>
/// De dónde viene una carpeta de red (<c>//servidor/recurso</c>). Es lo que la identifica, la registre el usuario o la monte el sistema: así se
/// reconoce aunque vuelva en otra ruta.
/// </summary>
internal static class ShareAddress
{
    /// <summary>La misma siempre: sin separador final ni usuario, en minúsculas. «//usuario@NAS.local/Series» → «//nas.local/series».</summary>
    public static string KeyOf(string address)
    {
        var a = address.Trim();
        var at = a.IndexOf('@');
        var slash = a.Length > 2 ? a.IndexOf('/', 2) : -1;
        if (a.StartsWith("//", StringComparison.Ordinal) && at > 1 && (slash < 0 || at < slash))
        {
            a = "//" + a[(at + 1)..];
        }

        return Path.TrimEndingDirectorySeparator(a).ToLowerInvariant();
    }

    /// <summary>Sin saber de dónde viene (null), solo se reconoce por la marca de sesión.</summary>
    public static DeviceIdentity IdentityOf(string? address) => address is null ? DeviceIdentity.Empty : DeviceIdentity.Of(("share", KeyOf(address)));
}
