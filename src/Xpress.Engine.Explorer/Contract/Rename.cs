namespace Xpress.Engine.Explorer;

/// <summary>Cómo se cambia el nombre a muchos de una vez. Primero se busca y reemplaza, después las mayúsculas y al final la plantilla.</summary>
internal sealed record RenameRule
{
    /// <summary>
    /// El nombre nuevo, sin extensión. <c>{name}</c>, el que tenía; <c>{n}</c> o <c>{n:000}</c>, un número que sube; <c>{date:yyyy-MM-dd}</c>,
    /// cuándo se cambió; <c>{folder}</c>, la carpeta en la que está. Por defecto <c>{name}</c>.
    /// </summary>
    public string Template { get; init; } = "{name}";

    /// <summary>Lo que se quita del nombre que tenía. Null, nada.</summary>
    public string? Find { get; init; }

    /// <summary>Lo que se pone en su lugar.</summary>
    public string Replace { get; init; } = "";

    /// <summary><see cref="Find"/> es una expresión regular, y <see cref="Replace"/> puede usar sus grupos (<c>$1</c>). Por defecto no.</summary>
    public bool IsRegex { get; init; }

    /// <summary>Distingue mayúsculas al buscar. Por defecto no.</summary>
    public bool MatchCase { get; init; }

    public NameCase Case { get; init; } = NameCase.Keep;

    /// <summary>La extensión nueva de los ficheros, sin punto; «», ninguna. Null (por defecto), la que tenía.</summary>
    public string? Extension { get; init; }

    /// <summary>El primer <c>{n}</c>.</summary>
    public int Start { get; init; } = 1;

    /// <summary>Cuánto sube cada vez.</summary>
    public int Step { get; init; } = 1;
}

/// <summary>Las mayúsculas de un nombre.</summary>
internal enum NameCase
{
    /// <summary>Como están.</summary>
    Keep,
    Lower,
    Upper,

    /// <summary>La primera de cada palabra.</summary>
    Title,

    /// <summary>Solo la primera.</summary>
    Sentence,
}

/// <summary>Un cambio de nombre antes de hacerlo. La interfaz lo enseña, y puede corregir a mano el nombre o quitarlo de la lista.</summary>
/// <param name="NewName">El nombre nuevo, con extensión.</param>
/// <param name="Problem">Por qué no se puede. Null si se puede.</param>
internal sealed record RenameStep(string Path, string NewName, string? Problem = null)
{
    /// <summary>Se queda como está.</summary>
    public bool IsSame => System.IO.Path.GetFileName(Path) == NewName;
}
