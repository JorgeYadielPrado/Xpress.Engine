using Xpress.Engine.Copy.Next.Platforms;

namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>
/// El parcial de un intento: <c>nombre.&lt;intento&gt;.xpart</c> junto al destino. Un fichero con su
/// nombre final siempre está completo: el parcial se verifica, se le pone la fecha y solo entonces se
/// renombra. Si el intento no acaba, se quita.
/// </summary>
internal static class PartFile
{
    /// <summary>Un parcial nuevo para <paramref name="destination"/>, propio de este intento.</summary>
    public static string For(string destination) =>
        $"{destination}.{Guid.NewGuid().ToString("N")[..8]}{Paths.PartExtension}";

    /// <summary>Si es un parcial con el nombre que les da el motor (nunca un <c>.xpart</c> cualquiera del usuario).</summary>
    public static bool IsOurs(string path)
    {
        if (!path.EndsWith(Paths.PartExtension, StringComparison.Ordinal)) return false;
        var tag = Path.GetExtension(path.AsSpan(0, path.Length - Paths.PartExtension.Length));
        return tag.Length == 9 && tag[1..].IndexOfAnyExcept("0123456789abcdef") < 0;
    }

    /// <summary>
    /// Abre el parcial para escribirlo. Asíncrono, como el motor viejo: en macOS, con tres destinos a la
    /// vez, escribir con el manejador síncrono iba al doble de tiempo (medido en F2,
    /// <c>SpeedComparisonTests</c>).
    /// </summary>
    public static Microsoft.Win32.SafeHandles.SafeFileHandle Create(string part) =>
        File.OpenHandle(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.Asynchronous);

    /// <summary>Verifica el tamaño, pone la fecha del origen y le da el nombre final.</summary>
    public static void Seal(string part, string destination, long expected, DateTime lastWriteUtc)
    {
        var length = new FileInfo(part).Length;
        if (length != expected) throw new ReasonException(ReasonCode.SourceChanged);
        File.SetLastWriteTimeUtc(part, lastWriteUtc);
        File.Move(part, destination, overwrite: true);
    }

    /// <summary>Cada cuánto se vuelca lo escrito mientras se escribe (lo decide cada sistema).</summary>
    public static readonly long FlushEvery = Platform.Current.FlushEvery;

    /// <summary>Lo asegura en el disco (los grandes y los compartidos; los pequeños directos, no).</summary>
    public static void Flush(Microsoft.Win32.SafeHandles.SafeFileHandle handle) => Platform.Current.Flush(handle);

    /// <summary>
    /// Quita el parcial de un intento que no terminó. Si no se puede, se queda: nunca engaña a nadie (no
    /// tiene su nombre final). Devuelve si quedó.
    /// </summary>
    public static bool Discard(string? part)
    {
        if (part is null) return false;
        try
        {
            File.Delete(part);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning(e.Message);
            return true;
        }
    }
}

/// <summary>Un fallo con su razón (el origen cambió, el destino no está…).</summary>
internal class ReasonException(ReasonCode code, string? detail = null) : IOException(Texts.Reason(code, detail, null))
{
    public ReasonCode Code { get; } = code;
    public string? Detail { get; } = detail;
}
