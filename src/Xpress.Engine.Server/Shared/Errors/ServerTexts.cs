using System.Globalization;
using System.Resources;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Server.Shared.Errors;

/// <summary>Los errores del propio servidor; los de cada módulo los tiene él. Su texto está en <c>Resources/Strings*.resx</c>, con el mismo nombre.</summary>
internal enum ErrorCode
{
    InvalidRequest,
    RouteNotFound,
    MethodNotAllowed,
    NotFromHere,
    KeyRequired,
    Unexpected,
}

/// <summary>Lo que le pasa a un dato de la petición. Su texto está con los demás.</summary>
internal enum FieldProblem
{
    FieldMissing,
    FieldInvalid,
}

/// <summary>Los errores del servidor con su código HTTP y su texto.</summary>
/// <param name="language">El idioma de ahora.</param>
internal sealed class ServerTexts(Func<CultureInfo> language)
{
    private static readonly ResourceManager _strings = new("Xpress.Engine.Server.Resources.Strings", typeof(ServerTexts).Assembly);

    public CultureInfo Language => language();

    public Error Error(ErrorCode code) => new(StatusOf(code), code.ToString(), Find(code.ToString()));

    /// <summary>El de un módulo. Su texto está con los demás, con ese nombre.</summary>
    public Error Error(int status, string code) => new(status, code, Find(code));

    /// <summary>Algo de un módulo que no existe.</summary>
    public Error NotFound(string code) => Error(StatusCodes.Status404NotFound, code);

    public string Text(FieldProblem problem) => Text(problem.ToString());

    /// <summary>Cualquier otro texto, por su nombre.</summary>
    public string Text(string name, params object[] args) => args.Length == 0 ? Find(name) : string.Format(language(), Find(name), args);

    private string Find(string key) => _strings.GetString(key, language()) ?? key;

    private static int StatusOf(ErrorCode code) => code switch
    {
        ErrorCode.KeyRequired => StatusCodes.Status401Unauthorized,
        ErrorCode.NotFromHere => StatusCodes.Status403Forbidden,
        ErrorCode.RouteNotFound => StatusCodes.Status404NotFound,
        ErrorCode.MethodNotAllowed => StatusCodes.Status405MethodNotAllowed,
        ErrorCode.Unexpected => StatusCodes.Status500InternalServerError,
        _ => StatusCodes.Status400BadRequest,
    };
}
