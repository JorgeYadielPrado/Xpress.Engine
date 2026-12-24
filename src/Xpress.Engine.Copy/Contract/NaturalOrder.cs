namespace Xpress.Engine.Copy;

/// <summary>
/// Orden natural, como el explorador y la suite: «Cap 2» antes que «Cap 10». Los números se comparan
/// por su valor; el resto, sin distinguir mayúsculas y, a igualdad, con ellas.
/// </summary>
internal sealed class NaturalOrder : IComparer<string>
{
    public static NaturalOrder Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var (a, nextI) = Number(x, i);
                var (b, nextJ) = Number(y, j);
                var byValue = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                if (byValue != 0)
                {
                    return byValue;
                }

                i = nextI;
                j = nextJ;
                continue;
            }
            // Iguales, o la misma letra sin tildes ni mayúsculas de por medio (lo normal en rutas con el mismo principio): no hace
            // falta la comparación del idioma, que es lenta. Con ella, «Álbum» va con la A y no al final.
            var same = x[i] == y[j] || (char.IsAscii(x[i]) && char.IsAscii(y[j]) && char.ToUpperInvariant(x[i]) == char.ToUpperInvariant(y[j]));
            if (!same && string.Compare(x, i, y, j, 1, StringComparison.CurrentCultureIgnoreCase) is not 0 and var byChar)
            {
                return byChar;
            }

            i++;
            j++;
        }
        var byLength = (x.Length - i).CompareTo(y.Length - j);
        return byLength != 0 ? byLength : string.CompareOrdinal(x, y);
    }

    /// <summary>Los dígitos desde <paramref name="start"/>, sin ceros a la izquierda, y dónde acaban.</summary>
    private static (string Digits, int End) Number(string s, int start)
    {
        var end = start;
        while (end < s.Length && char.IsAsciiDigit(s[end]))
        {
            end++;
        }

        var digits = s[start..end].TrimStart('0');
        return (digits, end);
    }
}
