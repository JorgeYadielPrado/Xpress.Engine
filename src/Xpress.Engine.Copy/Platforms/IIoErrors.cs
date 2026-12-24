namespace Xpress.Engine.Copy.Platforms;

/// <summary>Qué quiere decir un error de disco, según los códigos de cada sistema.</summary>
internal interface IIoErrors
{
    /// <summary>
    /// El código si un error de E/S (su <see cref="Exception.HResult"/>) es definitivo: repetir escribiría
    /// lo mismo para fallar igual. Null si merece reintento. Se decide por el código, nunca por el dispositivo.
    /// </summary>
    public ReasonCode? PermanentError(int hresult);

    /// <summary>
    /// El error dice que el camino al fichero se cortó (red caída, servidor que no responde, recurso que
    /// desaparece): no es culpa del fichero, y no se gasta un intento por él sin mirar antes qué se cayó.
    /// </summary>
    public bool IsNetworkError(int hresult);

    /// <summary>
    /// El dispositivo no admite escribir sin caché (un recurso SMB, un sistema de ficheros sin <c>O_DIRECT</c>). Solo tiene
    /// sentido con un fichero creado así.
    /// </summary>
    public bool IsUnbufferedRejected(int hresult);
}
