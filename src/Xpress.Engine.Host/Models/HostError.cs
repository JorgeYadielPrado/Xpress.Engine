namespace Xpress.Engine.Host.Models;

/// <summary>
/// Un error para la interfaz: el texto, en el idioma del servidor, para enseñarlo tal cual, y su
/// código fijo, para decidir qué hacer. El código nunca cambia con el idioma: la interfaz compara
/// el código, jamás el texto. Es la clave del texto en <c>Resources/Strings*.resx</c> (por ejemplo
/// <c>PeerNotResponding</c>), o el <see cref="MessageCode"/>/<see cref="ReasonCode"/> si viene del
/// engine. Null solo si el error no es nuestro (el mensaje del sistema, tal cual).
/// </summary>
/// <param name="Error">El texto, para enseñarlo.</param>
/// <param name="Code">El código fijo, para decidir.</param>
public sealed record HostError(string Error, string? Code)
{
    /// <summary>El error de una excepción: con su código si es del host o del engine.</summary>
    public static HostError From(Exception e) => new(e.Message,
        e.Data[HostTexts.CodeKey] as string
        ?? EngineErrors.MessageOf(e)?.ToString()
        ?? EngineErrors.ReasonOf(e)?.ToString());
}
