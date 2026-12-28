using System.Globalization;
using System.Resources;
using Xpress.Engine.Copy;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Devices;

/// <summary>
/// Los textos propios de esta librería (<c>Resources/Strings*.resx</c>; el neutro es el inglés). Lo que el motor tiene que
/// entender (ocupado, desconectado) lleva su razón (<see cref="ReasonException"/>); lo demás del celular, un <see cref="PhoneProblem"/>.
/// </summary>
internal static class DeviceTexts
{
    // Solo lectura y sin estado: el lector de recursos, no un ajuste global.
    private static readonly ResourceManager _strings = new("Xpress.Engine.Devices.Resources.Strings", typeof(DeviceTexts).Assembly);

    /// <summary>El texto de una clave en esa cultura (null: la de la interfaz del hilo).</summary>
    public static string Get(string key, CultureInfo? culture) =>
        _strings.GetString(key, culture ?? CultureInfo.CurrentUICulture) ?? key;   // nunca lanza: si faltara, la clave

    /// <summary>El texto de una clave con sus marcadores rellenos, en esa cultura.</summary>
    public static string Format(string key, CultureInfo? culture, params object?[] args) =>
        string.Format(culture ?? CultureInfo.CurrentUICulture, Get(key, culture), args);

    private const string _problemData = "Xpress.Engine.Devices.PhoneProblem";

    /// <summary>Un error con el texto de un problema, que lo guarda: quien lo coja decide por él sin mirar el texto.</summary>
    public static TException Error<TException>(Func<string, TException> create, PhoneProblem problem, params object?[] args) where TException : Exception
    {
        var error = create(Format(problem.ToString(), null, args));
        error.Data[_problemData] = problem;
        return error;
    }

    /// <summary>Qué le pasó al celular. Null si el error no es de aquí.</summary>
    public static PhoneProblem? ProblemOf(Exception error) => error.Data[_problemData] as PhoneProblem?;
}

/// <summary>Lo que un celular no deja o no hace. Su texto está en los recursos, con el mismo nombre.</summary>
internal enum PhoneProblem
{
    PhoneNoResponse,
    PhoneNotAFolder,
    PhoneUploadClosed,
    PhoneWriteNotSequential,
    PhoneReadNotSequential,
    PhoneNotSaved,
    PhoneFolderMissing,
    PhoneNameTaken,
    PhoneCreateFailed,
    PhoneFolderNotCreated,
    PhoneRenameSameFolder,
    PhoneItemMissing,
    PhoneRenameFailed,
    PhoneRootNotDeletable,
    PhoneDeleteRefused,
    PhoneDeleteFailed,
    PhoneDeleteRefusedItem,
    PhoneFolderNotReturned,
    PhoneRenameRefused,
    PhoneDataRejected,
}
