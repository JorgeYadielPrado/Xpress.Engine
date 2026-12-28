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

    /// <summary>Copiar sin que sea trabajo del destino: no sale en su lista, sus cuentas ni su historial. No se puede mover así. La carpeta
    /// puede no existir: se crea cuando le toca. Por defecto no.</summary>
    public Apart Apart { get; init; }
}

/// <summary>Copiar aparte del trabajo del destino, y cuándo.</summary>
internal enum Apart
{
    /// <summary>Es trabajo suyo, como todo. Por defecto.</summary>
    No,

    /// <summary>Ya: lo que se le esté copiando espera en su byte y sigue después. Nunca se escriben dos cosas a la vez en un disco.</summary>
    Now,

    /// <summary>Cuando ya no le quede nada por copiar.</summary>
    AfterWork,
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
