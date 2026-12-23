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
    CannotWrite,
}

/// <summary>Los textos del explorador: todo lo que puede ver una persona sale de aquí. El neutro es el inglés.</summary>
internal static class Texts
{
    internal static ResourceManager Strings { get; } = new("Xpress.Engine.Explorer.Resources.Strings", typeof(Texts).Assembly);

    public static string Format(TextKey key, params object?[] args) =>
        string.Format(CultureInfo.CurrentUICulture, Strings.GetString(key.ToString(), CultureInfo.CurrentUICulture) ?? key.ToString(), args);
}
