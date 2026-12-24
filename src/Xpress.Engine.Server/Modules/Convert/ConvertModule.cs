using Xpress.Engine.Convert;
using Xpress.Engine.Server.Modules.Convert.Shared;

namespace Xpress.Engine.Server.Modules.Convert;

/// <summary>Convertir vídeo y audio. Sus rutas se encuentran solas.</summary>
internal static class ConvertModule
{
    /// <param name="folder">Dónde guarda lo suyo.</param>
    /// <param name="toolsFolder">Dónde están FFmpeg y ffprobe; null, junto al programa o los del sistema.</param>
    public static IServiceCollection AddConvertModule(this IServiceCollection services, string folder, string? toolsFolder) => services
        .AddSingleton(_ => new ConvertEngine(new ConvertOptions { Folder = folder, ToolsFolder = toolsFolder }))   // el servidor lo cierra al parar
        .AddSingleton<ConvertErrors>();
}
