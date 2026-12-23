namespace Xpress.Engine.Server.Next.Shared;

/// <summary>Qué páginas pueden hablar con el servidor desde un navegador: la ventana de la app y, en desarrollo, la de este equipo.</summary>
internal static class WebAccess
{
    public static IServiceCollection AddWebAccess(this IServiceCollection services) => services.AddCors(o => o.AddDefaultPolicy(p => p
        .SetIsOriginAllowed(origin => Uri.TryCreate(origin, UriKind.Absolute, out var from) && (from.Scheme == "tauri" || from.Host is "localhost" or "127.0.0.1" or "tauri.localhost"))
        .AllowAnyHeader().AllowAnyMethod()));
}
