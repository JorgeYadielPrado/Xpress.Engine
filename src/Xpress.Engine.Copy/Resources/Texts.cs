using System.Globalization;
using System.Resources;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Copy;

/// <summary>Las claves de los textos del motor (<c>Resources/Strings*.resx</c>).</summary>
internal enum TextKey
{
    CommandHasNoOwner,
    CommandHasTwoOwners,
    EffectHasNoRunner,
    EffectHasTwoRunners,
    TargetMissing,
    NothingToCopy,
    NoTargets,
    CustomFolderMissing,
    InvalidFolderName,
    SmallFileLimitOutOfRange,
    SharedChunkOutOfRange,
    SharedRamPositive,
    ProcessRamPositive,
    ExtraRamNegative,
    KeepFreeRamNegative,
    MaxRamPositive,
    IsolatedChunkOutOfRange,
    IsolatedChunkTooBig,
    UnbufferedChunkAlignment,
    DeviceOnlyIsolated,
    DeviceNotUnbuffered,
    RetriesNegative,
    RetryDelaysNegative,
    PlanBatchPositive,
    StallTimeoutPositive,
    PauseLimitPositive,
    KeepAwakeReason,
    JobFinished,
    SessionMarkerValidityPositive,
    TargetHasWork,
    DeviceIsConnected,
    TargetStillConnected,
    TargetPathInUse,
    NoteTooLong,
    UnknownTarget,
    MoveNeedsRecycleBin,
    CloneSourceIsTarget,
    CloneOnlyCopies,
    PlacedOnlyCopies,
    CloneSourceEmpty,
    MoveOnlyCopies,
    MoveNotFromPhone,
    TargetNotConnected,
    BeingCopied,
    PathOutsideTarget,
    PathNotReserved,
    ParallelOutOfRange,
    ReaderFolderMissing,
    ReaderSameDisk,
    ReaderNotAPhone,
    ReaderNothingPending,
    HelperHasNothing,
    HelperAlreadyHelping,
}

/// <summary>
/// Los textos del motor en un idioma. Todo texto que puede ver una persona sale de aquí por su clave;
/// nunca un literal en el código. El neutro es el inglés.
/// </summary>
internal static class Texts
{
    /// <summary>La clave que una excepción del motor guarda en <see cref="Exception.Data"/>.</summary>
    internal const string KeyData = "Xpress.Engine.Copy.TextKey";

    /// <summary>Y los datos de su texto.</summary>
    internal const string ArgsData = "Xpress.Engine.Copy.TextArgs";

    private static readonly ResourceManager _strings = new("Xpress.Engine.Copy.Resources.Strings", typeof(Texts).Assembly);

    /// <summary>El texto de una clave, con sus marcadores rellenos, en <paramref name="culture"/> (o el de la UI).</summary>
    public static string Format(TextKey key, CultureInfo? culture, params object?[] args)
    {
        culture ??= CultureInfo.CurrentUICulture;
        var text = _strings.GetString(key.ToString(), culture) ?? key.ToString();
        return args.Length == 0 ? text : string.Format(culture, text, args);
    }

    /// <summary>
    /// El texto de una razón (<c>Reason_&lt;código&gt;</c>). <paramref name="detail"/> es el mensaje del
    /// sistema, cuando lo hay: la razón «Other» es solo eso.
    /// </summary>
    public static string Reason(ReasonCode code, string? detail, CultureInfo? culture)
    {
        culture ??= CultureInfo.CurrentUICulture;
        var text = _strings.GetString("Reason_" + code, culture) ?? code.ToString();
        return string.Format(culture, text, detail ?? "");
    }

    /// <summary>La frase de un evento (<c>Event_&lt;nombre&gt;</c>).</summary>
    public static string Event(string name, CultureInfo culture, params object?[] args) =>
        string.Format(culture, _strings.GetString("Event_" + name, culture) ?? name, args);

    /// <summary>Un tamaño legible: 512 B, 3,4 MB, 1,2 GB.</summary>
    public static string Size(long bytes, CultureInfo culture)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        for (; Math.Abs(value) >= 1024 && unit < units.Length - 1; unit++)
        {
            value /= 1024;
        }

        return string.Format(culture, "{0:0.#} {1}", value, units[unit]);
    }

    /// <summary>El mensaje de un error en ese idioma, si es del motor; si no, el suyo.</summary>
    public static string Describe(Exception error, CultureInfo culture) => error switch
    {
        ReasonException reason => Reason(reason.Code, reason.Detail, culture),
        _ when Enum.TryParse<TextKey>(error.Data[KeyData] as string, out var key) => Format(key, culture, error.Data[ArgsData] as object?[] ?? []),
        _ => error.Message,
    };

    /// <summary>El código fijo de un error, para decidir sin mirar el texto. Null si no es del motor.</summary>
    public static string? CodeOf(Exception error) => error is ReasonException reason ? reason.Code.ToString() : error.Data[KeyData] as string;

    /// <summary>Crea una excepción con el texto de una clave, en el idioma de la UI, y guarda la clave.</summary>
    public static TException Error<TException>(Func<string, TException> create, TextKey key, params object?[] args)
        where TException : Exception
    {
        var error = create(Format(key, null, args));
        error.Data[KeyData] = key.ToString();
        error.Data[ArgsData] = args;
        return error;
    }
}
