namespace Xpress.Engine.Index.Names;

/// <summary>Orden natural de dos nombres doblados: «cap 2» antes que «cap 10».</summary>
internal static class NameOrder
{
    public static int Compare(ReadOnlySpan<byte> x, ReadOnlySpan<byte> y)
    {
        while (!x.IsEmpty && !y.IsEmpty)
        {
            if (char.IsAsciiDigit((char)x[0]) && char.IsAsciiDigit((char)y[0]))
            {
                var a = TakeNumber(ref x);
                var b = TakeNumber(ref y);
                var byValue = a.Length != b.Length ? a.Length - b.Length : a.SequenceCompareTo(b);
                if (byValue != 0)
                {
                    return byValue;
                }

                continue;
            }
            if (x[0] != y[0])
            {
                return x[0] - y[0];
            }

            x = x[1..];
            y = y[1..];
        }
        return x.Length - y.Length;
    }

    /// <summary>Los dígitos del principio, sin ceros a la izquierda.</summary>
    private static ReadOnlySpan<byte> TakeNumber(ref ReadOnlySpan<byte> text)
    {
        var end = text.IndexOfAnyExceptInRange((byte)'0', (byte)'9');
        var number = end < 0 ? text : text[..end];
        text = text[number.Length..];
        return number.TrimStart((byte)'0');
    }
}
