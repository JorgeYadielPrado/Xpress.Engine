using Xpress.Engine.Server.Shared.Errors;

namespace Xpress.Engine.Server.Shared;

/// <summary>Qué páginas pueden hablar con el servidor desde un navegador: la ventana de la app y, en desarrollo, la de este equipo.</summary>
internal static class WebAccess
{
    private static readonly string[] _here = ["localhost", "127.0.0.1", "tauri.localhost"];

    public static IServiceCollection AddWebAccess(this IServiceCollection services) => services.AddCors(o => o.AddDefaultPolicy(p => p
        .SetIsOriginAllowed(IsFromHere)
        .AllowAnyHeader().AllowAnyMethod()
        .SetPreflightMaxAge(TimeSpan.FromHours(1))));   // con clave, el navegador pregunta antes de cada petición: que se acuerde

    /// <summary>
    /// CORS solo impide leer la respuesta: la orden de una página cualquiera llegaría igual. Y una web puede hacer que su nombre
    /// apunte a este equipo, así que tampoco vale otro nombre que el de aquí. Un programa no manda origen: pasa.
    /// </summary>
    public static void UseOnlyFromHere(this WebApplication app)
    {
        var texts = app.Services.GetRequiredService<ServerTexts>();
        app.Use((context, next) =>
        {
            var origin = context.Request.Headers.Origin.ToString();
            return IsHere(context.Request.Host.Host) && (origin.Length == 0 || IsFromHere(origin))
                ? next(context)
                : context.AnswerAsync(texts.Error(ErrorCode.NotFromHere));
        });
    }

    private static bool IsFromHere(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var from) && (from.Scheme == "tauri" || IsHere(from.Host));

    private static bool IsHere(string host) => _here.Contains(host, StringComparer.OrdinalIgnoreCase);
}
