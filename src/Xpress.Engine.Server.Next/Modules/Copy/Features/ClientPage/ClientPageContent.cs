using System.Reflection;

namespace Xpress.Engine.Server.Next.Modules.Copy.Features.ClientPage;

/// <summary>Lo único que se puede pedir por el puerto de los clientes: la página y cómo va.</summary>
internal static class ClientPageContent
{
    private static readonly Lazy<byte[]> Page = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("client-page.html")!;
        using var page = new MemoryStream();
        stream.CopyTo(page);
        return page.ToArray();
    });

    /// <param name="progress">Cómo va, en JSON.</param>
    public static async Task AnswerAsync(HttpContext context, Func<Task<byte[]>> progress)
    {
        var (request, response) = (context.Request, context.Response);
        response.Headers.CacheControl = "no-store";
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.ContentSecurityPolicy =
            "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; img-src data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        var isPage = request.Path == "/";
        if (!HttpMethods.IsGet(request.Method) || !isPage && request.Path != "/state")
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        response.ContentType = isPage ? "text/html; charset=utf-8" : "application/json; charset=utf-8";
        await response.Body.WriteAsync(isPage ? Page.Value : await progress(), context.RequestAborted);
    }
}
