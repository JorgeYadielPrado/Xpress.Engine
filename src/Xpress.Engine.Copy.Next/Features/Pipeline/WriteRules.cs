namespace Xpress.Engine.Copy.Next.Features.Pipeline;

/// <summary>Cómo se escribe un fichero.</summary>
internal enum WriteStyle
{
    /// <summary>
    /// Pequeño: el sistema lo copia entero al parcial y se renombra, sin asegurarlo en el disco uno a uno
    /// (como la suite). Asegurar cada uno multiplica el tiempo por ocho con miles de pequeños.
    /// </summary>
    Direct,

    /// <summary>Grande: por trozos con el búfer del motor, y asegurado en el disco antes de renombrar.</summary>
    Streamed,
}

/// <summary>Qué estilo toca a cada fichero.</summary>
internal static class WriteRules
{
    /// <summary>
    /// Hasta aquí, un fichero es pequeño (1 MB, como el motor viejo). En F2 pasa a ser el ajuste por
    /// destino (<c>SmallFileLimit</c> y <c>SmallFileCopy</c>), con este valor por defecto.
    /// </summary>
    public const long SmallFileLimit = 1024 * 1024;

    public static WriteStyle StyleOf(long length) => length < SmallFileLimit ? WriteStyle.Direct : WriteStyle.Streamed;
}
