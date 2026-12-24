using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Xpress.Engine.Server.Shared;

/// <summary>Por qué no se pudo.</summary>
/// <param name="Status">Su código HTTP: va en la respuesta, no en el JSON.</param>
/// <param name="Code">Fijo, para decidir.</param>
/// <param name="Message">El texto, en el idioma del motor, para enseñarlo.</param>
/// <param name="Fields">Los datos de la petición que están mal, con lo que le pasa a cada uno.</param>
internal sealed record Error([property: JsonIgnore] int Status, string Code, string Message, IReadOnlyDictionary<string, string>? Fields = null);

/// <summary>Lo que tiene todo resultado, traiga datos o no.</summary>
internal interface IResultWithError
{
    public Error? Error { get; }
}

/// <summary>Lo que contesta toda ruta que no devuelve datos: bien, o por qué no.</summary>
internal sealed record Result([property: MemberNotNullWhen(false, "Error")] bool Ok, Error? Error = null) : IResultWithError
{
    public static Result Done { get; } = new(true);

    public static implicit operator Result(Error error) => new(false, error);
}

/// <summary>Lo que contesta toda ruta que devuelve datos: los datos, o por qué no.</summary>
internal sealed record Result<T>([property: MemberNotNullWhen(true, "Data"), MemberNotNullWhen(false, "Error")] bool Ok, T? Data = default, Error? Error = null)
    : IResultWithError where T : class
{
    public static implicit operator Result<T>(T data) => new(true, data);

    public static implicit operator Result<T>(Error error) => new(false, null, error);
}
