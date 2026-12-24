namespace Xpress.Engine.Copy.Features.Pipeline;

/// <summary>
/// Vigila que un parcial se escriba entero y en orden: cada trozo empieza justo donde acabó el anterior,
/// y al final lo escrito es el fichero entero. Un hueco (un trozo que no llegó) dejaría el tamaño bien y
/// ceros dentro, y la comprobación de tamaño no lo vería: aquí el intento falla y el parcial no se sella.
/// </summary>
internal sealed class SequentialWrite(long expected)
{
    public long Written { get; private set; }

    /// <summary>El siguiente trozo: tiene que empezar donde acabó el anterior y traer algo.</summary>
    public void Next(long offset, int length)
    {
        if (offset != Written || length <= 0)
        {
            throw new ReasonException(ReasonCode.IncompleteWrite);
        }

        Written += length;
    }

    /// <summary>El último trozo no llegó a escribirse: se sigue desde <paramref name="written"/>.</summary>
    public void BackTo(long written) => Written = written;

    /// <summary>Se acabó de escribir: tiene que estar el fichero entero.</summary>
    public void Complete()
    {
        if (Written != expected)
        {
            throw new ReasonException(ReasonCode.IncompleteWrite);
        }
    }
}
