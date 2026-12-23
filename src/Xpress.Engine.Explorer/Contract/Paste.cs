namespace Xpress.Engine.Explorer;

/// <summary>Cómo se pega.</summary>
internal sealed record PasteOptions
{
    /// <summary>
    /// Mover en vez de copiar. Dentro del mismo disco es al momento; a otro, el origen se quita cuando el destino lo tiene completo y
    /// asegurado. Por defecto, copiar.
    /// </summary>
    public bool Move { get; init; }

    /// <summary>Qué se hace si allí ya hay algo con ese nombre. Por defecto se guardan los dos: nunca se pierde nada sin pedirlo.</summary>
    public Existing Existing { get; init; } = Existing.KeepBoth;
}

/// <summary>Ya hay algo con ese nombre.</summary>
internal enum Existing
{
    /// <summary>Lo que llega se guarda entero con otro nombre: «Fotos (2)». Por defecto.</summary>
    KeepBoth,

    /// <summary>Se queda lo que había. Dos carpetas se juntan y solo entra lo que falta.</summary>
    Skip,

    /// <summary>Queda lo que llega. Dos carpetas se juntan: lo que solo está allí se queda. Una carpeta nunca sustituye a un fichero, ni al revés.</summary>
    Replace,
}

/// <summary>Algo que se quiere pegar donde ya hay otro con su nombre, para preguntar.</summary>
internal sealed record Clash(Entry Source, Entry There);
