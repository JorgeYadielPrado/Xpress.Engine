namespace Xpress.Engine.Copy;

/// <summary>
/// Pieza de diagnóstico: frena la lectura del origen y la escritura en cada destino para ver con calma
/// lo que pasa (una demo, una prueba a mano de pausas o cambios de lector). Se pasa en
/// <see cref="EngineServices.Throttle"/>; por defecto no hay ninguna. No es para producción: el motor
/// espera lo que devuelva sin plazo.
/// </summary>
public interface IIoThrottle
{
    /// <summary>Antes de leer cada trozo del origen (<paramref name="path"/>, <paramref name="size"/> bytes).</summary>
    Task BeforeReadAsync(string path, int size);

    /// <summary>Antes de escribir cada bloque de <paramref name="size"/> bytes en <paramref name="target"/>.</summary>
    Task BeforeWriteAsync(Target target, int size);
}
