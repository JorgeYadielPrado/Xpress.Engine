using System.Resources;
using Xpress.Engine.Copy.Next;

[assembly: NeutralResourcesLanguage("en")]

namespace Xpress.Engine.Server.Next.Shared.Errors;

/// <summary>Los errores del servidor. Su texto está en <c>Resources/Strings*.resx</c>, con el mismo nombre.</summary>
internal enum ErrorCode
{
    InvalidRequest,
    RouteNotFound,
    MethodNotAllowed,
    CopyNotFound,
    TargetNotFound,
    Unexpected,
}

/// <summary>Los errores del servidor con su código HTTP y su texto, en el idioma del motor.</summary>
internal sealed class ServerTexts(CopyEngine engine)
{
    private static readonly ResourceManager Strings = new("Xpress.Engine.Server.Next.Resources.Strings", typeof(ServerTexts).Assembly);

    public Error Error(ErrorCode code) => new(StatusOf(code), code.ToString(), Strings.GetString(code.ToString(), engine.Culture) ?? code.ToString());

    private static int StatusOf(ErrorCode code) => code switch
    {
        ErrorCode.InvalidRequest => StatusCodes.Status400BadRequest,
        ErrorCode.MethodNotAllowed => StatusCodes.Status405MethodNotAllowed,
        ErrorCode.Unexpected => StatusCodes.Status500InternalServerError,
        _ => StatusCodes.Status404NotFound,
    };
}
