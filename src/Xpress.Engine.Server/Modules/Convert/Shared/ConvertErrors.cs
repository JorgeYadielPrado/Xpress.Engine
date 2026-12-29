using Xpress.Engine.Convert;
using Xpress.Engine.Convert.Planning;
using Xpress.Engine.Server.Shared;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Modules.Convert.Shared;

/// <summary>Los errores previstos al convertir, y por qué no se pudo cada fichero.</summary>
internal sealed class ConvertErrors(ServerTexts texts)
{
    /// <returns>Null si el perfil vale.</returns>
    public Error? Check(ConvertProfile profile) => ProfileCheck.BadField(profile) is { } field ? Invalid($"profile.{field}") : null;

    /// <param name="field">El dato que no vale, como en el JSON.</param>
    public Error Invalid(string field) =>
        texts.Error(ErrorCode.InvalidRequest) with { Fields = new Dictionary<string, string> { [field] = texts.Text(FieldProblem.FieldInvalid) } };

    /// <summary>Lo que se pidió no se puede con ese fichero.</summary>
    public Error Of(ConvertProblem problem) => new(StatusCodes.Status409Conflict, problem.ToString(), ConvertTexts.Of(problem, texts.Language));

    /// <summary>La cola no se pudo guardar en ese fichero, o traer de él.</summary>
    public Error Of(CarryProblem problem) => new(StatusCodes.Status409Conflict, problem.ToString(), ConvertTexts.Of(problem, texts.Language));

    /// <param name="detail">Lo que dijo FFmpeg, si dijo algo.</param>
    /// <returns>Null si no le pasa nada.</returns>
    public Problem? Tell(ConvertProblem? problem, string? detail = null) =>
        problem is { } one ? new Problem(one, ConvertTexts.Of(one, texts.Language), detail) : null;
}

/// <summary>Por qué no se puede, o no se pudo, con un fichero.</summary>
/// <param name="Code">Fijo, para decidir.</param>
/// <param name="Message">El texto, en el idioma del motor.</param>
/// <param name="Detail">Lo que dijo FFmpeg, en inglés: para quien lo sepa leer.</param>
internal sealed record Problem(ConvertProblem Code, string Message, string? Detail);
