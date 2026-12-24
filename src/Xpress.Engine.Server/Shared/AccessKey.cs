using System.Security.Cryptography;
using System.Text;
using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Shared;

/// <summary>
/// La clave de quien arrancó el servidor: con ella, solo se contesta a quien la trae. Sin ella, a cualquier programa de este equipo.
/// Llega por una variable de entorno y no como argumento, que lo ve cualquiera en la lista de procesos.
/// </summary>
internal static class AccessKey
{
    private const string _variable = "XPRESS_ENGINE_KEY";
    private const string _header = "X-Api-Key";

    /// <summary>Para el canal en vivo desde una página: <c>EventSource</c> no puede mandar cabeceras.</summary>
    private const string _query = "key";

    public static string? FromEnvironment() => Environment.GetEnvironmentVariable(_variable) is { Length: > 0 } key ? key : null;

    public static void UseAccessKey(this WebApplication app, string? key)
    {
        if (key is null)
        {
            return;
        }

        var texts = app.Services.GetRequiredService<ServerTexts>();
        var expected = Encoding.UTF8.GetBytes(key);
        app.Use((context, next) => CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(Given(context.Request)))
            ? next(context)
            : context.AnswerAsync(texts.Error(ErrorCode.KeyRequired)));
    }

    private static string Given(HttpRequest request) =>
        request.Headers[_header].ToString() is { Length: > 0 } header ? header : request.Query[_query].ToString();
}
