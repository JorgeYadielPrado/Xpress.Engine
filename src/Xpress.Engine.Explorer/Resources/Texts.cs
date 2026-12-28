using System.Globalization;
using System.Resources;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Explorer;

/// <summary>Las claves de los textos del explorador (<c>Resources/Strings*.resx</c>).</summary>
internal enum TextKey
{
    PathNotFull,
    FolderGone,
    NotConnected,
    NoAnswer,
    SearchMissing,
    FileGone,
    AlreadyExists,
    NameMissing,
    InvalidName,
    WholeDisk,
    OtherDisk,
    TargetInside,
    NothingAsked,
    NoTrash,
    NotDeleted,
    LinkNotCopied,
    InsideItself,
    InvalidRule,
    NotChecksums,
    Busy,
    CannotRead,
    CannotMove,
    OnlyCopied,
    SameDevice,
    CannotWrite,
    ApartOnlyCopies,
}

/// <summary>Los textos del explorador: todo lo que puede ver una persona sale de aquí. El neutro es el inglés.</summary>
internal static class Texts
{
    internal static ResourceManager Strings { get; } = new("Xpress.Engine.Explorer.Resources.Strings", typeof(Texts).Assembly);

    private const string _keyData = "Xpress.Engine.Explorer.TextKey";

    public static string Format(TextKey key, params object?[] args) =>
        string.Format(CultureInfo.CurrentUICulture, Strings.GetString(key.ToString(), CultureInfo.CurrentUICulture) ?? key.ToString(), args);

    /// <summary>Un error con el texto de una clave, que la guarda: quien lo coja decide por ella sin mirar el texto.</summary>
    public static TException Error<TException>(Func<string, TException> create, TextKey key, params object?[] args) where TException : Exception
    {
        var error = create(Format(key, args));
        error.Data[_keyData] = key.ToString();
        return error;
    }

    /// <summary>La clave de un error. Null si no es del explorador.</summary>
    public static string? CodeOf(Exception error) => error.Data[_keyData] as string;
}
