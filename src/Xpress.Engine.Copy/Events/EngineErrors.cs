using Xpress.Engine.Copy.Internal;

namespace Xpress.Engine.Copy;

/// <summary>
/// Reconoce las excepciones del engine por su código estable, sin mirar el texto. Para mostrarlas
/// en otro idioma: <see cref="CopyEngine.Describe(Exception)"/>.
/// </summary>
public static class EngineErrors
{
    /// <summary>El código del mensaje si la excepción es del engine (validación, explorador…); si no, null.</summary>
    public static MessageCode? MessageOf(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Data[Texts.MessageKey] as MessageCode?;
    }

    /// <summary>El código de la razón si es un error de copia del engine (origen cambiado, tamaño…); si no, null.</summary>
    public static ReasonCode? ReasonOf(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error.Data[Texts.ReasonKey] as ReasonCode?;
    }

    /// <summary>Los datos del mensaje (rutas, tamaños…), en el orden de sus marcadores <c>{0}</c>, <c>{1}</c>…</summary>
    public static IReadOnlyList<object?> ArgsOf(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Texts.ArgsOf(error);
    }

    /// <summary>
    /// Un error de copia con su motivo, para un driver de destino (<see cref="ITargetDriver"/>): el
    /// engine lo trata y lo traduce igual que los suyos (por ejemplo, <see cref="ReasonCode.WrongSize"/>
    /// o <see cref="ReasonCode.TargetUnavailable"/>).
    /// </summary>
    public static IOException Reason(ReasonCode code, params object?[] args) => new ReasonIOException(code, args);

    /// <summary>
    /// Una excepción del tipo que se quiera (<see cref="FileNotFoundException"/>…) con una razón del
    /// engine: lleva su código y sus datos, y el engine la traduce a su idioma como las suyas. Su texto
    /// sale en <see cref="System.Globalization.CultureInfo.CurrentUICulture"/>. A diferencia de
    /// <see cref="Reason(ReasonCode, object?[])"/>, el engine la clasifica por su tipo, como un error
    /// del sistema (desconexión, reintento…).
    /// </summary>
    public static E Reason<E>(Func<string, E> create, ReasonCode code, params object?[] args) where E : Exception
    {
        ArgumentNullException.ThrowIfNull(create);
        return Texts.Current.Error(create, code, args);
    }

    /// <summary>Lo mismo con un mensaje del engine (<see cref="MessageCode"/>): errores de uso, no de copia.</summary>
    public static E Message<E>(Func<string, E> create, MessageCode code, params object?[] args) where E : Exception
    {
        ArgumentNullException.ThrowIfNull(create);
        return Texts.Current.Error(create, code, args);
    }
}
