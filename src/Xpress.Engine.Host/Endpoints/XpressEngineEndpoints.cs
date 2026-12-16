namespace Xpress.Engine.Host.Endpoints;

/// <summary>Todos los endpoints del host (<c>/api/…</c> y la documentación en <c>/docs</c>) de una vez.</summary>
public static class XpressEngineEndpoints
{
    /// <summary>Mapea todos los endpoints del host, la documentación y el documento OpenAPI.</summary>
    public static IEndpointRouteBuilder MapXpressEngine(this IEndpointRouteBuilder app)
    {
        app.MapHealthEndpoints();
        app.MapSnapshotEndpoints();
        app.MapSettingsEndpoints();
        app.MapDevicesEndpoints();
        app.MapNetworkSharesEndpoints();
        app.MapNetworkEndpoints();
        app.MapLiveEndpoints();
        app.MapTargetsEndpoints();
        app.MapExplorerEndpoints();
        app.MapWorkEndpoints();
        app.MapReadersEndpoints();
        app.MapCopyEndpoints();
        app.MapFavoriteEndpoints();
        app.MapRemoveEndpoints();
        app.MapTodayEndpoints();
        app.MapSessionsEndpoints();
        app.MapDocsEndpoints();
        // El contrato de todo lo anterior, para generar clientes (docs/site/openapi.json es su copia).
        app.MapOpenApi(Hosting.HostOpenApi.Path);
        return app;
    }
}
