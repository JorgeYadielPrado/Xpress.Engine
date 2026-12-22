using System.Globalization;
using System.Resources;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Copy.Next;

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
    RetriesNegative,
    RetryDelaysNegative,
    PlanBatchPositive,
    StallTimeoutPositive,
    JobFinished,
    SessionMarkerValidityPositive,
    TargetHasWork,
    TargetStillConnected,
    TargetPathInUse,
    UnknownTarget,
    MoveNeedsRecycleBin,
    CloneSourceIsTarget,
    CloneOnlyCopies,
    CloneSourceEmpty,
    MoveOnlyCopies,
    TargetNotConnected,
    BeingCopied,
    PathOutsideTarget,
    PathNotReserved,
    ParallelOutOfRange,
    ReaderFolderMissing,
    ReaderSameDisk,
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

    private static readonly ResourceManager Strings = new("Xpress.Engine.Copy.Next.Resources.Strings", typeof(Texts).Assembly);

    /// <summary>El texto de una clave, con sus marcadores rellenos, en <paramref name="culture"/> (o el de la UI).</summary>
    public static string Format(TextKey key, CultureInfo? culture, params object?[] args)
    {
        culture ??= CultureInfo.CurrentUICulture;
        var text = Strings.GetString(key.ToString(), culture) ?? key.ToString();
        return args.Length == 0 ? text : string.Format(culture, text, args);
    }

    /// <summary>
    /// El texto de una razón (<c>Reason_&lt;código&gt;</c>). <paramref name="detail"/> es el mensaje del
    /// sistema, cuando lo hay: la razón «Other» es solo eso.
    /// </summary>
    public static string Reason(ReasonCode code, string? detail, CultureInfo? culture)
    {
        culture ??= CultureInfo.CurrentUICulture;
        var text = Strings.GetString("Reason_" + code, culture) ?? code.ToString();
        return string.Format(culture, text, detail ?? "");
    }

    /// <summary>Crea una excepción con el texto de una clave, en el idioma de la UI, y guarda la clave.</summary>
    public static TException Error<TException>(Func<string, TException> create, TextKey key, params object?[] args)
        where TException : Exception
    {
        var error = create(Format(key, null, args));
        error.Data[KeyData] = key.ToString();
        return error;
    }
}
